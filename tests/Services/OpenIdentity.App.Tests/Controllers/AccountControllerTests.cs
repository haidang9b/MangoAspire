using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Moq;
using OpenIddict.Abstractions;
using OpenIdentity.App.Controllers;
using OpenIdentity.App.Entities;
using OpenIdentity.App.Models;
using Shouldly;
using System.Security.Claims;

namespace OpenIdentity.App.Tests.Controllers;

public class AccountControllerTests
{
    private readonly Mock<UserManager<ApplicationUser>> _userManager = new(
        Mock.Of<IUserStore<ApplicationUser>>(), null!, null!, null!, null!, null!, null!, null!, null!);

    private readonly Mock<RoleManager<IdentityRole>> _roleManager = new(
        Mock.Of<IRoleStore<IdentityRole>>(), null!, null!, null!, null!);

    private readonly Mock<SignInManager<ApplicationUser>> _signInManager;

    private readonly AccountController _controller;

    public AccountControllerTests()
    {
        _signInManager = new Mock<SignInManager<ApplicationUser>>(
            _userManager.Object,
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            null!, null!, null!, null!);

        _controller = new AccountController(
            _signInManager.Object,
            _userManager.Object,
            _roleManager.Object,
            Mock.Of<IOpenIddictApplicationManager>(),
            Mock.Of<ILogger<AccountController>>());
    }

    [Fact]
    public async Task Login_When_PasswordIsWrong_Then_CountsTheFailureTowardsLockout()
    {
        // Arrange
        _signInManager.Setup(m => m.PasswordSignInAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
            .ReturnsAsync(SignInResult.Failed);
        var model = new LoginViewModel { Username = "customer1@gmail.com", Password = "wrong" };

        // Act
        await _controller.Login(model);

        // Assert
        _signInManager.Verify(m => m.PasswordSignInAsync("customer1@gmail.com", "wrong", false, true), Times.Once);
        _controller.ModelState[string.Empty]!.Errors.ShouldHaveSingleItem().ErrorMessage.ShouldBe("Invalid login attempt.");
    }

    [Fact]
    public async Task Login_When_AccountIsLockedOut_Then_ShowsTheLockedOutMessage()
    {
        // Arrange
        _signInManager.Setup(m => m.PasswordSignInAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
            .ReturnsAsync(SignInResult.LockedOut);
        var model = new LoginViewModel { Username = "customer1@gmail.com", Password = "Customer123*" };

        // Act
        await _controller.Login(model);

        // Assert
        _controller.ModelState[string.Empty]!.Errors.ShouldHaveSingleItem().ErrorMessage.ShouldBe(AccountOptions.LockedOutErrorMessage);
    }

    [Fact]
    public async Task Register_When_Succeeded_Then_StoresNoRoleClaim()
    {
        // Arrange - the role comes from role membership when a token is issued; a stored copy
        // outlives the membership (BUGHUNT-001).
        _userManager.Setup(m => m.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()))
            .ReturnsAsync(IdentityResult.Success);
        IEnumerable<Claim> stored = [];
        _userManager.Setup(m => m.AddClaimsAsync(It.IsAny<ApplicationUser>(), It.IsAny<IEnumerable<Claim>>()))
            .Callback<ApplicationUser, IEnumerable<Claim>>((_, claims) => stored = [.. claims])
            .ReturnsAsync(IdentityResult.Success);
        var model = new RegisterViewModel
        {
            Username = "new-user",
            Email = "new-user@example.com",
            Password = "Password123*",
        };

        // Act
        await _controller.Register(model);

        // Assert
        _userManager.Verify(m => m.AddToRoleAsync(It.IsAny<ApplicationUser>(), "Customer"), Times.Once);
        stored.ShouldNotBeEmpty();
        stored.ShouldNotContain(claim => claim.Type == OpenIddictConstants.Claims.Role);
    }
}
