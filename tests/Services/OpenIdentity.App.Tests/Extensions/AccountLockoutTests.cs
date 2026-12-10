using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenIdentity.App.Extensions;
using Shouldly;

namespace OpenIdentity.App.Tests.Extensions;

/// <summary>
/// SEC-CRED-001: sign-in never counted failures, so a password could be guessed without limit.
/// </summary>
public class AccountLockoutTests
{
    [Fact]
    public void AddOpenIdentityServices_When_Registered_Then_LocksAnAccountForFifteenMinutesAfterFiveFailures()
    {
        // Arrange - Production, so no development certificate is created; nothing connects.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:openidentitydb"] = "Host=localhost;Database=openidentitydb",
        });

        // Act
        builder.AddOpenIdentityServices();
        using var provider = builder.Services.BuildServiceProvider();
        var lockout = provider.GetRequiredService<IOptions<IdentityOptions>>().Value.Lockout;

        // Assert
        lockout.MaxFailedAccessAttempts.ShouldBe(5);
        lockout.DefaultLockoutTimeSpan.ShouldBe(TimeSpan.FromMinutes(15));
        lockout.AllowedForNewUsers.ShouldBeTrue();
    }
}
