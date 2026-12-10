using ChatAgent.App.Configurations;
using ChatAgent.App.Data.Entities;
using ChatAgent.App.Guards.Authorization;
using ChatAgent.App.Guards.Grounding;
using ChatAgent.App.Plugins;
using ChatAgent.App.Services;
using Mango.Core.Auth;
using Mango.Core.Domain;
using Mango.RestApis.Requests;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Moq;
using Shouldly;
using System.Text.Json;

namespace ChatAgent.App.Tests.Guards.Authorization;

/// <summary>
/// Pins that <see cref="ToolAuthorizationFilter"/> vetoes on the path the agent actually uses.
/// </summary>
/// <remarks>
/// <para>
/// The filter is only worth anything if it runs during <b>automatic</b> function calling. That is
/// a different Semantic Kernel code path from a direct <c>kernel.InvokeAsync</c>: the model
/// requests a call, SK dispatches it internally, and the agent never invokes the function itself.
/// A filter that fired only on direct invocation would pass every test in
/// <see cref="ToolAuthorizationFilterTests"/> and stop nothing in production.
/// </para>
/// <para>
/// The call is therefore executed through the same API a connector uses once it has parsed a tool
/// call from the model - see the remarks on <c>RunAutoInvokeAsync</c>.
/// </para>
/// </remarks>
public class ToolAuthorizationAutoInvokeTests
{
    private static ToolAuthorizationFilter CreateFilter(ToolAuthorizationDecision decision)
    {
        var authorizer = new Mock<IToolAuthorizer>();
        authorizer.Setup(x => x.AuthorizeAsync(
                It.IsAny<string>(),
                It.IsAny<IReadOnlyDictionary<string, object?>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(decision);

        return new ToolAuthorizationFilter(
            authorizer.Object,
            Options.Create(new AIAgentConfiguration()),
            NullLogger<ToolAuthorizationFilter>.Instance);
    }

    /// <summary>
    /// Executes the model's requested call the way a connector does.
    /// </summary>
    /// <remarks>
    /// Driving a real auto-invocation loop from a test is not possible here: the loop lives in the
    /// connector (the OpenAI one), not in a generic wrapper over <see cref="IChatCompletionService"/>,
    /// so a fake completion service that returns a <see cref="FunctionCallContent"/> is simply
    /// never acted upon. An earlier version of this test did exactly that, and its "deny" case
    /// passed while the tool was not running in either case - the assertion was vacuous.
    ///
    /// <see cref="FunctionCallContent.InvokeAsync(Kernel, CancellationToken)"/> is the API the
    /// connector calls once it has parsed a tool call, so this is the real seam: if the filter
    /// runs here, it runs during automatic function calling.
    /// </remarks>
    private static async Task<bool> RunAutoInvokeAsync(ToolAuthorizationDecision decision)
    {
        var invoked = false;

        var function = KernelFunctionFactory.CreateFromMethod(
            (Guid productId, int quantity) =>
            {
                invoked = true;
                return "added to cart";
            },
            "AddProductAsync");

        var arguments = new KernelArguments
        {
            ["productId"] = Guid.NewGuid(),
            ["quantity"] = 2,
        };

        var kernel = Kernel.CreateBuilder().Build();
        kernel.Plugins.AddFromFunctions("cart", [function]);
        kernel.FunctionInvocationFilters.Add(CreateFilter(decision));

        // What the model asked for, and what the connector turns it into.
        var call = new FunctionCallContent("AddProductAsync", "cart", "call-1", arguments);

        await call.InvokeAsync(kernel);

        return invoked;
    }

    [Fact]
    public async Task AutoFunctionCalling_When_AuthorizerDenies_Then_TheToolNeverRuns()
    {
        var invoked = await RunAutoInvokeAsync(
            ToolAuthorizationDecision.Deny("insufficient-stock", "Only 1 left."));

        // If this ever fails, the filter is not on the auto-invoke path and the entire
        // authorization stage is decorative - move it to an IAutoFunctionInvocationFilter
        // registered before GroundingCaptureFilter that sets Result and skips next().
        invoked.ShouldBeFalse();
    }

    [Fact]
    public async Task AutoFunctionCalling_When_AuthorizerAllows_Then_TheToolRuns()
    {
        var invoked = await RunAutoInvokeAsync(ToolAuthorizationDecision.Allow);

        invoked.ShouldBeTrue();
    }

    [Fact]
    public async Task AutoFunctionCalling_When_RealCartPluginRequestsOverTheQuantityCap_Then_CartApiIsNeverCalled()
    {
        // Arrange - BUGHUNT-001: the real plugin, authorizer and filter, so the function carries the
        // name Semantic Kernel gives it at runtime rather than one a test chose. Every rule keys off
        // that name, and while it differed from the catalogue no write tool was ever authorized.
        // The product exists, is priced and has stock, so the quantity cap is the only rule that can deny.
        var cap = Configuration.Value.ToolAuthorization.MaxQuantityPerAdd;
        var dbContext = TestChatAgentDbContext.Create();
        var productId = Guid.NewGuid();
        dbContext.Products.Add(new Product
        {
            Id = productId,
            Name = "Pho Bo",
            Description = "Beef noodle soup",
            CategoryName = "Noodles",
            ImageUrl = "http://localhost/pho.png",
            Price = 12.50m,
            AvailableStock = cap * 10,
            UpdatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();

        var cartApi = new Mock<ICartApi>();
        cartApi.Setup(api => api.AddToCartAsync(It.IsAny<AddToCartRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<bool>.Create(true));
        var (kernel, cart) = ImportBehindTheRealAuthorizer(new CartPlugin(cartApi.Object, SignedIn), dbContext);

        // Found by its parameters, then requested under whatever name the kernel advertises to the model.
        var addProduct = cart.Single(f => f.Metadata.Parameters.Any(p => p.Name == "quantity"));
        var call = new FunctionCallContent(addProduct.Name, cart.Name, "call-1", new KernelArguments
        {
            ["productId"] = productId,
            ["quantity"] = cap + 1,
        });

        // Act
        var result = await call.InvokeAsync(kernel);

        // Assert
        cartApi.Verify(
            api => api.AddToCartAsync(It.IsAny<AddToCartRequestDto>(), It.IsAny<CancellationToken>()),
            Times.Never);
        using var denial = JsonDocument.Parse(result.Result?.ToString() ?? "{}");
        denial.RootElement.GetProperty("reason").GetString()
            .ShouldBe($"I can add between 1 and {cap} of an item at a time.");
    }

    [Fact]
    public async Task AutoFunctionCalling_When_TheCustomerAsksToCheckOut_Then_GetsTheManualCheckoutGuidance()
    {
        // Arrange - BUGHUNT-001: checkout only tells the customer to finish the order themselves. Once
        // authorization started running it was treated as a write, and the default kill switch, which
        // never listed it, refused every request.
        var (kernel, checkout) = ImportBehindTheRealAuthorizer(new CheckoutPlugin(), TestChatAgentDbContext.Create());
        var function = checkout.Single();
        var call = new FunctionCallContent(function.Name, checkout.Name, "call-1", []);

        // Act
        var result = await call.InvokeAsync(kernel);

        // Assert
        result.Result?.ToString().ShouldBe("Please manual checkout");
    }

    private static readonly IOptions<AIAgentConfiguration> Configuration = Options.Create(new AIAgentConfiguration());

    private static readonly ICurrentUserContext SignedIn =
        Mock.Of<ICurrentUserContext>(u => u.UserId == "customer-1" && u.IsAuthenticated == true);

    /// <summary>
    /// Imports a real plugin as <c>AgentService</c> does, behind the real authorizer and filter, so
    /// each function carries the name Semantic Kernel gives it at runtime.
    /// </summary>
    private static (Kernel Kernel, KernelPlugin Plugin) ImportBehindTheRealAuthorizer(
        object plugin,
        TestChatAgentDbContext dbContext)
    {
        var authorizer = new ToolAuthorizer(
            dbContext,
            SignedIn,
            new GroundingContext(),
            new ToolWriteBudget(),
            Configuration,
            NullLogger<ToolAuthorizer>.Instance);

        var kernel = Kernel.CreateBuilder().Build();
        var imported = kernel.ImportPluginFromObject(plugin);
        kernel.FunctionInvocationFilters.Add(
            new ToolAuthorizationFilter(authorizer, Configuration, NullLogger<ToolAuthorizationFilter>.Instance));

        return (kernel, imported);
    }
}
