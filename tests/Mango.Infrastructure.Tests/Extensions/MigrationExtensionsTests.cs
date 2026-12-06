using Mango.Infrastructure.Extensions;
using Mango.Infrastructure.Tests.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Mango.Infrastructure.Tests.Extensions;

/// <summary>
/// REFACTOR-CONFIG-001: the shared <c>MigrateDatabaseAsync</c> runs the startup validation before it
/// touches the database, so a bad setting never migrates or seeds.
/// </summary>
public class MigrationExtensionsTests
{
    [Fact]
    public async Task MigrateDatabaseAsync_When_OptionsAreInvalid_Then_ThrowsBeforeMigrating()
    {
        // Arrange
        using var host = BuildHost(identityApp: "identity-app");

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(
            () => host.MigrateDatabaseAsync<OutboxTestDbContext>());

        // Assert
        exception.Message.ShouldContain("ServiceUrls:IdentityApp");
    }

    [Fact]
    public async Task MigrateDatabaseAsync_When_OptionsAreValid_Then_GoesOnToMigrate()
    {
        // Arrange - EF InMemory cannot migrate; reaching its "relational only" refusal shows that the
        // validation passed and the migration was attempted.
        using var host = BuildHost(identityApp: "https://localhost:5001");

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => host.MigrateDatabaseAsync<OutboxTestDbContext>());

        // Assert
        exception.ShouldNotBeOfType<OptionsValidationException>();
    }

    private static IHost BuildHost(string identityApp)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceUrls:IdentityApp"] = identityApp
        });
        builder.Services.AddServiceUrlsOptions(builder.Configuration);
        builder.Services.AddDbContext<OutboxTestDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        return builder.Build();
    }
}
