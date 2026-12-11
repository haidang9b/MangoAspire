using Mango.Core.Caching;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OpenIdentity.App.Controllers;
using OpenIdentity.App.Entities;
using OpenIdentity.App.Services;
using Shouldly;
using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace OpenIdentity.App.Tests.Controllers;

/// <summary>
/// BUGHUNT-001: the principal Identity builds for a token carries the user's stored claims, and
/// registrations before SEC-AUTH-001 stored <c>role: Admin</c> there. Tokens must name only the roles
/// the user holds now.
/// </summary>
public class AuthorizationControllerTests
{
    [Fact]
    public async Task CreatePrincipalAsync_When_UserHasNoRolesLeft_Then_IssuesNoRoleAndNoSecurityStamp()
    {
        // Arrange - what Identity builds for a pre-SEC-AUTH-001 account since removed from every
        // role: its stored role claim and the security stamp, with no role membership left.
        var user = new ApplicationUser { Id = "user-1", UserName = "user1@example.com", Name = "Jane Customer" };
        var userManager = new Mock<UserManager<ApplicationUser>>(
            Mock.Of<IUserStore<ApplicationUser>>(), null!, null!, null!, null!, null!, null!, null!, null!);
        userManager.Setup(m => m.GetUserIdAsync(user)).ReturnsAsync(user.Id);
        userManager.Setup(m => m.FindByIdAsync(user.Id)).ReturnsAsync(user);
        userManager.Setup(m => m.GetRolesAsync(user)).ReturnsAsync([]);
        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object,
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            null!, null!, null!, null!);
        signInManager.Setup(m => m.CreateUserPrincipalAsync(user)).ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(userManager.Object.Options.ClaimsIdentity.SecurityStampClaimType, "STAMP"),
            new Claim(Claims.Role, "Admin"),
        ], IdentityConstants.ApplicationScheme)));

        // The service's own in-process cache, in front of the mocked UserManager.
        using var services = new ServiceCollection().AddLogging().AddCacheManager().BuildServiceProvider();
        var profileCache = new UserProfileCache(services.GetRequiredService<ICacheManager>(), userManager.Object);
        var controller = new AuthorizationController(signInManager.Object, userManager.Object, profileCache);

        // Act
        var principal = await controller.CreatePrincipalAsync(user);

        // Assert
        principal.FindAll(Claims.Role).ShouldBeEmpty();
        principal.FindFirst("AspNet.Identity.SecurityStamp").ShouldBeNull();
        principal.FindFirst(Claims.Subject).ShouldNotBeNull().Value.ShouldBe(user.Id);
    }

    [Fact]
    public void ApplyRoleClaims_When_UserHasNoRoles_Then_RemovesStoredRoleClaims()
    {
        // Arrange - a stored role claim left behind after the user was removed from every role.
        var identity = new ClaimsIdentity(
        [
            new Claim(Claims.Subject, "user-1"),
            new Claim(Claims.Role, "Admin"),
        ]);

        // Act
        AuthorizationController.ApplyRoleClaims(identity, []);

        // Assert
        identity.FindAll(Claims.Role).ShouldBeEmpty();
        identity.FindFirst(Claims.Subject).ShouldNotBeNull().Value.ShouldBe("user-1");
    }

    [Fact]
    public void ApplyRoleClaims_When_UserHasRoles_Then_EmitsOnlyCurrentRoles()
    {
        // Arrange
        var identity = new ClaimsIdentity(
        [
            new Claim(Claims.Subject, "user-1"),
            new Claim(Claims.Role, "Admin"),
        ]);

        // Act
        AuthorizationController.ApplyRoleClaims(identity, ["Customer"]);

        // Assert
        identity.FindAll(Claims.Role).Select(claim => claim.Value).ShouldBe(["Customer"]);
    }
}
