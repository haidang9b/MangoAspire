using OpenIdentity.App.Controllers;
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
        identity.FindFirst(Claims.Subject)?.Value.ShouldBe("user-1");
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
