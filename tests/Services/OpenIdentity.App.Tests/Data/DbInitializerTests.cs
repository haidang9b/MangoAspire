using Mango.Core.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Moq;
using OpenIddict.Abstractions;
using OpenIdentity.App.Data;
using OpenIdentity.App.Entities;
using OpenIdentity.App.Models;
using Shouldly;
using System.Security.Claims;

namespace OpenIdentity.App.Tests.Data;

public class DbInitializerTests
{
    private readonly Mock<UserManager<ApplicationUser>> _userManager = new(
        Mock.Of<IUserStore<ApplicationUser>>(), null!, null!, null!, null!, null!, null!, null!, null!);

    private readonly Mock<RoleManager<IdentityRole>> _roleManager = new(
        Mock.Of<IRoleStore<IdentityRole>>(), null!, null!, null!, null!);

    private readonly List<Claim> _storedClaims = [];

    public DbInitializerTests()
    {
        _userManager.Setup(m => m.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()))
            .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(m => m.AddClaimsAsync(It.IsAny<ApplicationUser>(), It.IsAny<IEnumerable<Claim>>()))
            .Callback<ApplicationUser, IEnumerable<Claim>>((_, claims) => _storedClaims.AddRange(claims))
            .ReturnsAsync(IdentityResult.Success);
    }

    [Fact]
    public async Task InitializeAsync_When_SeedingUsers_Then_StoresNoRoleClaim()
    {
        // Arrange - roles come from role membership when a token is issued (BUGHUNT-001).
        var initializer = CreateInitializer(SeedUsers());

        // Act
        await initializer.InitializeAsync(CancellationToken.None);

        // Assert
        _userManager.Verify(m => m.AddToRoleAsync(It.IsAny<ApplicationUser>(), "Admin"), Times.Once);
        _storedClaims.ShouldNotBeEmpty();
        _storedClaims.ShouldNotContain(claim => claim.Type == OpenIddictConstants.Claims.Role);
    }

    private DbInitializer CreateInitializer(SeedUsersOptions seedUsers)
        => new(
            _userManager.Object,
            _roleManager.Object,
            Mock.Of<IOpenIddictApplicationManager>(),
            Mock.Of<IOpenIddictScopeManager>(),
            Options.Create(seedUsers),
            Options.Create(new OpenIddictClientsOptions()));

    private static SeedUsersOptions SeedUsers() => new()
    {
        Admin = new SeedUserOptions
        {
            Id = "a1111111-1111-1111-1111-111111111111",
            UserName = "admin1@gmail.com",
            Email = "admin1@gmail.com",
            Password = "Admin123*",
            Role = "Admin",
            FirstName = "John",
            LastName = "Admin",
        },
        Customer = new SeedUserOptions
        {
            Id = "c2222222-2222-2222-2222-222222222222",
            UserName = "customer1@gmail.com",
            Email = "customer1@gmail.com",
            Password = "Customer123*",
            Role = "Customer",
            FirstName = "Jane",
            LastName = "Customer",
        },
    };
}
