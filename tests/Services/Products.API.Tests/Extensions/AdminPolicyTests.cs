using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Products.API.Extensions;

namespace Products.API.Tests.Extensions;

/// <summary>
/// The policy guarding <c>/api/settings</c>. Mirrors Mango.Orchestrators' admin policy, so both
/// identity providers' token shapes (scope as one or many claims, role casing) are accepted.
/// </summary>
public class AdminPolicyTests
{
    [Theory]
    [InlineData("role", "Admin")]                 // the raw JWT claim type
    [InlineData(ClaimTypes.Role, "admin")]        // mapped by JwtBearer; case differs by provider
    public async Task AddAdminPolicy_When_AdminWithMangoScope_Then_Allows(string roleClaimType, string role)
    {
        // Arrange
        var user = Authenticated(new Claim("scope", "openid mango"), new Claim(roleClaimType, role));

        // Act
        var allowed = await AuthorizeAsync(user);

        // Assert
        allowed.ShouldBeTrue();
    }

    [Fact]
    public async Task AddAdminPolicy_When_ScopeSentAsSeparateClaims_Then_Allows()
    {
        // Arrange
        var user = Authenticated(new Claim("scope", "openid"), new Claim("scope", "mango"), new Claim("role", "Admin"));

        // Act
        var allowed = await AuthorizeAsync(user);

        // Assert
        allowed.ShouldBeTrue();
    }

    [Fact]
    public async Task AddAdminPolicy_When_CustomerRole_Then_Denies()
    {
        // Arrange
        var user = Authenticated(new Claim("scope", "mango"), new Claim("role", "Customer"));

        // Act
        var allowed = await AuthorizeAsync(user);

        // Assert
        allowed.ShouldBeFalse();
    }

    [Fact]
    public async Task AddAdminPolicy_When_AdminWithoutMangoScope_Then_Denies()
    {
        // Arrange
        var user = Authenticated(new Claim("scope", "openid profile"), new Claim("role", "Admin"));

        // Act
        var allowed = await AuthorizeAsync(user);

        // Assert
        allowed.ShouldBeFalse();
    }

    [Fact]
    public async Task AddAdminPolicy_When_Anonymous_Then_Denies()
    {
        // Arrange
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scope", "mango"), new Claim("role", "Admin")]));

        // Act
        var allowed = await AuthorizeAsync(user);

        // Assert
        allowed.ShouldBeFalse();
    }

    private static ClaimsPrincipal Authenticated(params Claim[] claims)
        => new(new ClaimsIdentity(claims, authenticationType: "Bearer"));

    private static async Task<bool> AuthorizeAsync(ClaimsPrincipal user)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(options => options.AddAdminPolicy());

        var authorization = services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
        var result = await authorization.AuthorizeAsync(user, resource: null, AuthorizationOptionsExtensions.AdminPolicy);
        return result.Succeeded;
    }
}
