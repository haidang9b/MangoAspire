using FluentValidation;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.ProcessedMessages;
using Mediator.Abstractions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ShoppingCart.API.Extensions;
using ShoppingCart.API.IntegrationHandlers;

namespace ShoppingCart.API.Tests.Features.Carts;

/// <summary>REL-SAGA-002: a failed or timed-out checkout gives the customer their cart back.</summary>
public class RestoreCartTests
{
    private const string UserId = "user-1";

    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly ShoppingCartDbContext _dbContext;

    public RestoreCartTests()
    {
        var options = new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ShoppingCartDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_CustomerHasNoCart_Then_CreatesCartWithTheLinesAndCoupon()
    {
        // Arrange - checkout deleted the cart when the saga started.
        var first = await SeedProductAsync();
        var second = await SeedProductAsync();

        // Act
        var result = await HandleAsync(Command("SAVE10", Line(first, 2), Line(second, 1)));

        // Assert
        result.Data.ShouldBeTrue();
        var cart = await LoadCartAsync();
        cart.CouponCode.ShouldBe("SAVE10");
        cart.CartDetails.Select(d => (d.ProductId, d.Count)).ShouldBe([(first, 2), (second, 1)], ignoreOrder: true);
    }

    [Fact]
    public async Task HandleAsync_When_CustomerHasACart_Then_MergesTheLinesAndKeepsItsCoupon()
    {
        // Arrange - the customer started a new cart before the restore arrived.
        var shared = await SeedProductAsync();
        var onlyRestored = await SeedProductAsync();
        var onlyCurrent = await SeedProductAsync();
        var cartId = await SeedCartAsync("CURRENT5", (shared, 3), (onlyCurrent, 1));

        // Act
        await HandleAsync(Command("SAVE10", Line(shared, 2), Line(onlyRestored, 4)));

        // Assert
        var cart = await LoadCartAsync();
        cart.Id.ShouldBe(cartId);
        cart.CouponCode.ShouldBe("CURRENT5");
        cart.CartDetails.Select(d => (d.ProductId, d.Count))
            .ShouldBe([(shared, 5), (onlyRestored, 4), (onlyCurrent, 1)], ignoreOrder: true);
        (await _dbContext.CartHeaders.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_CurrentCartHasNoCoupon_Then_TakesTheRestoredCoupon()
    {
        // Arrange
        var product = await SeedProductAsync();
        await SeedCartAsync(couponCode: string.Empty, (product, 1));

        // Act
        await HandleAsync(Command("SAVE10", Line(product, 1)));

        // Assert
        (await LoadCartAsync()).CouponCode.ShouldBe("SAVE10");
    }

    [Fact]
    public async Task HandleAsync_When_MergedCountPassesTheLineLimit_Then_CapsIt()
    {
        // Arrange
        var product = await SeedProductAsync();
        await SeedCartAsync(string.Empty, (product, 90));

        // Act
        await HandleAsync(Command(null, Line(product, 30)));

        // Assert
        (await LoadCartAsync()).CartDetails.Single().Count.ShouldBe(CartDetails.MaxCount);
    }

    [Fact]
    public async Task HandleAsync_When_LinesAreOutOfRange_Then_CapsLargeCountsAndDropsTheRest()
    {
        // Arrange - e.g. an over-stock checkout published past the cart (the e2e case).
        var large = await SeedProductAsync();
        var zero = await SeedProductAsync();
        var negative = await SeedProductAsync();

        // Act
        await HandleAsync(Command(null, Line(large, 1_000), Line(zero, 0), Line(negative, -3), Line(Guid.Empty, 2)));

        // Assert
        var line = (await LoadCartAsync()).CartDetails.ShouldHaveSingleItem();
        line.ProductId.ShouldBe(large);
        line.Count.ShouldBe(CartDetails.MaxCount);
    }

    [Fact]
    public async Task HandleAsync_When_ProductsAreUnknownOrDelisted_Then_SkipsThem()
    {
        // Arrange - a delisted product is tombstoned in the replica; an unknown one would break the FK.
        var listed = await SeedProductAsync();
        var delisted = await SeedProductAsync(isDeleted: true);

        // Act
        await HandleAsync(Command(null, Line(listed, 1), Line(delisted, 1), Line(Guid.NewGuid(), 1)));

        // Assert
        (await LoadCartAsync()).CartDetails.ShouldHaveSingleItem().ProductId.ShouldBe(listed);
    }

    [Fact]
    public async Task HandleAsync_When_NothingIsLeftToRestore_Then_CreatesNoCart()
    {
        // Arrange
        var delisted = await SeedProductAsync(isDeleted: true);

        // Act
        var result = await HandleAsync(Command("SAVE10", Line(delisted, 1)));

        // Assert
        result.Data.ShouldBeFalse();
        (await _dbContext.CartHeaders.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_SameProductListedTwice_Then_RestoresOneLineWithTheSum()
    {
        // Arrange
        var product = await SeedProductAsync();

        // Act
        await HandleAsync(Command(null, Line(product, 2), Line(product, 3)));

        // Assert
        (await LoadCartAsync()).CartDetails.ShouldHaveSingleItem().Count.ShouldBe(5);
    }

    [Fact]
    public async Task HandleAsync_When_CheckoutIsOlderThanTheRestoreBound_Then_LeavesTheCartAlone()
    {
        // Arrange (OQ-9): a long-stuck saga, or an old one swept on first deploy, must not bring back
        // items the customer has moved on from; here they rebuilt a cart meanwhile.
        var restored = await SeedProductAsync();
        var current = await SeedProductAsync();
        await SeedCartAsync(string.Empty, (current, 1));
        var command = Command("SAVE10", Line(restored, 2));
        command = WithCheckedOutAt(command, Now.UtcDateTime - RestoreCart.MaxRestoreAge - TimeSpan.FromSeconds(1));

        // Act
        var result = await HandleAsync(command);

        // Assert
        result.Data.ShouldBeFalse();
        var cart = await LoadCartAsync();
        cart.CouponCode.ShouldBe(string.Empty);
        cart.CartDetails.ShouldHaveSingleItem().ProductId.ShouldBe(current);
    }

    [Fact]
    public async Task HandleAsync_When_CheckoutIsWithinTheRestoreBound_Then_RestoresTheCart()
    {
        // Arrange - e.g. a saga that timed out after the default 15 minutes.
        var product = await SeedProductAsync();
        var command = WithCheckedOutAt(Command(null, Line(product, 2)), Now.UtcDateTime - TimeSpan.FromMinutes(16));

        // Act
        var result = await HandleAsync(command);

        // Assert
        result.Data.ShouldBeTrue();
        (await LoadCartAsync()).CartDetails.ShouldHaveSingleItem().Count.ShouldBe(2);
    }

    [Fact]
    public async Task HandleAsync_When_FirstAddToCartWinsTheRace_Then_MergesIntoThatCart()
    {
        // Arrange (review M4): the customer's first add-to-cart inserts their cart between the
        // restore's read and its insert; the unique index refuses the restore's cart.
        var root = new InMemoryDatabaseRoot();
        var databaseName = Guid.NewGuid().ToString();
        DbContextOptions<ShoppingCartDbContext> Options(params IInterceptor[] interceptors) => new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(databaseName, root).AddInterceptors(interceptors).Options;

        var restored = Guid.NewGuid();
        var addedMeanwhile = Guid.NewGuid();
        await using (var seed = new ShoppingCartDbContext(Options()))
        {
            seed.Products.AddRange(TestProduct(restored), TestProduct(addedMeanwhile));
            await seed.SaveChangesAsync();
        }

        var winnerId = Guid.NewGuid();
        var interceptor = new ConcurrentFirstCartInterceptor(async () =>
        {
            await using var other = new ShoppingCartDbContext(Options());
            var winner = new CartHeader { Id = winnerId, UserId = UserId, CouponCode = string.Empty };
            winner.CartDetails.Add(new CartDetails { Id = Guid.NewGuid(), CartHeaderId = winnerId, ProductId = addedMeanwhile, Count = 1 });
            other.CartHeaders.Add(winner);
            await other.SaveChangesAsync();
        });
        await using var dbContext = new ShoppingCartDbContext(Options(interceptor));
        var handler = new RestoreCart.Handler(dbContext, new FixedTimeProvider(Now), NullLogger<RestoreCart.Handler>.Instance);

        // Act
        var result = await handler.HandleAsync(Command("SAVE10", Line(restored, 2)), CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        await using var check = new ShoppingCartDbContext(Options());
        var cart = await check.CartHeaders.Include(h => h.CartDetails).SingleAsync();
        cart.Id.ShouldBe(winnerId);
        cart.CouponCode.ShouldBe("SAVE10");
        cart.CartDetails.Select(d => (d.ProductId, d.Count)).ShouldBe([(addedMeanwhile, 1), (restored, 2)], ignoreOrder: true);
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "user-1")]
    public void Validator_When_IdOrUserMissing_Then_Fails(bool hasId, string userId)
    {
        // Arrange
        var command = new RestoreCart.Command { Id = hasId ? Guid.NewGuid() : Guid.Empty, UserId = userId };

        // Act
        var result = new RestoreCart.Validator().Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_CheckoutFailedEventArrives_Then_SendsRestoreCartKeyedOnTheEventId()
    {
        // Arrange - the event's id is deterministic per saga, so IdentifiedBehavior drops a redelivery.
        var sender = new Mock<ISender>();
        var @event = new CheckoutFailedEvent
        {
            CorrelationId = Guid.NewGuid(),
            CartId = Guid.NewGuid(),
            UserId = UserId,
            CouponCode = "SAVE10",
            Items = [new CheckoutFailedEvent.CartItem { ProductId = Guid.NewGuid(), Count = 2 }],
            Reason = "Out of stock",
            CheckedOutAt = Now.UtcDateTime
        };
        var handler = new CheckoutFailedEventHandler(sender.Object, NullLogger<CheckoutFailedEventHandler>.Instance);
        using var consumerStopping = new CancellationTokenSource();

        // Act
        await handler.HandleAsync(@event, consumerStopping.Token);

        // Assert
        sender.Verify(s => s.SendAsync(It.Is<RestoreCart.Command>(c =>
            c.Id == @event.Id
            && c.CorrelationId == @event.CorrelationId
            && c.UserId == UserId
            && c.CouponCode == "SAVE10"
            && c.CheckedOutAt == @event.CheckedOutAt
            && c.Lines.Single().ProductId == @event.Items.Single().ProductId
            && c.Lines.Single().Count == 2), consumerStopping.Token), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_RestoreCartFailsValidation_Then_ThrowsSoTheMessageIsDeadLettered()
    {
        // Arrange - REFACTOR-VALIDATION-001: validation returns its failure; acked, the message would be lost.
        var sender = new Mock<ISender>();
        sender.Setup(s => s.SendAsync(It.IsAny<RestoreCart.Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<bool>.Invalid([new ValidationError("Id", "NotEmptyValidator", "invalid")]));
        var handler = new CheckoutFailedEventHandler(sender.Object, NullLogger<CheckoutFailedEventHandler>.Instance);

        // Act
        var act = () => handler.HandleAsync(new CheckoutFailedEvent
        {
            CorrelationId = Guid.NewGuid(),
            CartId = Guid.NewGuid(),
            UserId = UserId,
            Items = [],
            Reason = "Out of stock",
            CheckedOutAt = Now.UtcDateTime
        }, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<ValidationException>();
    }

    [Fact]
    public void AddServices_When_Registered_Then_RestoreCartRunsOnceThroughIdentifiedBehaviorInsideTheTransaction()
    {
        // Arrange - first registered = outermost; IdentifiedBehavior records the processed message in
        // TxBehavior's transaction, so a redelivered CheckoutFailedEvent restores nothing twice.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:shoppingcartdb"] = "Host=localhost;Database=shoppingcartdb",
                ["ServiceUrls:CouponsApi"] = "https://coupons-api",
                ["ServiceUrls:IdentityApp"] = "https://identity-app",
            })
            .Build();
        var services = new ServiceCollection();

        // Act
        services.AddServices(configuration);

        // Assert
        services.Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(LoggingBehavior<,>), typeof(ValidationBehavior<,>), typeof(TxBehavior<,>), typeof(IdentifiedBehavior<,>)]);
        services.ShouldContain(d => d.ServiceType == typeof(IProcessedMessageRepository));
        new RestoreCart.Command { UserId = UserId }.ShouldBeAssignableTo<IIdentifiedCommand<bool>>();
    }

    [Fact]
    public void ProcessedMessages_When_ModelBuiltWithNpgsql_Then_MapsToTheProcessedMessagesTable()
    {
        // Arrange
        using var dbContext = new ProductDbContextFactory().CreateDbContext([]);

        // Act
        var table = dbContext.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ProcessedMessage))?.GetTableName();

        // Assert
        table.ShouldBe("processed_messages");
    }

    private Task<ResultModel<bool>> HandleAsync(RestoreCart.Command command)
        => new RestoreCart.Handler(_dbContext, new FixedTimeProvider(Now), NullLogger<RestoreCart.Handler>.Instance)
            .HandleAsync(command, CancellationToken.None);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>
    /// On the first save, commits <paramref name="competingWrite"/> through another context and fails
    /// the way PostgreSQL does when the unique index on <c>cart_headers.user_id</c> refuses a second
    /// cart. EF InMemory does not enforce unique indexes.
    /// </summary>
    private sealed class ConcurrentFirstCartInterceptor(Func<Task> competingWrite) : SaveChangesInterceptor
    {
        private bool _raised;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (_raised)
            {
                return result;
            }

            _raised = true;
            await competingWrite();
            throw new DbUpdateException("An error occurred while saving the entity changes.", new PostgresException(
                "duplicate key value violates unique constraint \"ix_cart_headers_user_id\"",
                "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "ix_cart_headers_user_id"));
        }
    }

    private static RestoreCart.Command Command(string? couponCode, params RestoreCart.Command.Line[] lines) => new()
    {
        Id = Guid.NewGuid(),
        CorrelationId = Guid.NewGuid(),
        UserId = UserId,
        CouponCode = couponCode,
        Lines = lines
    };

    private static RestoreCart.Command.Line Line(Guid productId, int count) => new(productId, count);

    private static RestoreCart.Command WithCheckedOutAt(RestoreCart.Command command, DateTime checkedOutAt) => new()
    {
        Id = command.Id,
        CorrelationId = command.CorrelationId,
        UserId = command.UserId,
        CouponCode = command.CouponCode,
        Lines = command.Lines,
        CheckedOutAt = checkedOutAt
    };

    private static Product TestProduct(Guid id) => new()
    {
        Id = id,
        Name = "Test Product",
        Price = 9.99m,
        Description = "Description",
        CategoryName = "Category",
        ImageUrl = "https://example.com/image.png"
    };

    private async Task<CartHeader> LoadCartAsync()
    {
        _dbContext.ChangeTracker.Clear();
        return await _dbContext.CartHeaders.AsNoTracking().Include(h => h.CartDetails).SingleAsync(h => h.UserId == UserId);
    }

    private async Task<Guid> SeedProductAsync(bool isDeleted = false)
    {
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Test Product",
            Price = 9.99m,
            Description = "Description",
            CategoryName = "Category",
            ImageUrl = "https://example.com/image.png",
            IsDeleted = isDeleted
        };
        _dbContext.Products.Add(product);
        await _dbContext.SaveChangesAsync();
        return product.Id;
    }

    private async Task<Guid> SeedCartAsync(string couponCode, params (Guid ProductId, int Count)[] lines)
    {
        var header = new CartHeader { Id = Guid.NewGuid(), UserId = UserId, CouponCode = couponCode };
        foreach (var (productId, count) in lines)
        {
            header.CartDetails.Add(new CartDetails { Id = Guid.NewGuid(), CartHeaderId = header.Id, ProductId = productId, Count = count });
        }

        _dbContext.CartHeaders.Add(header);
        await _dbContext.SaveChangesAsync();
        _dbContext.ChangeTracker.Clear();
        return header.Id;
    }
}
