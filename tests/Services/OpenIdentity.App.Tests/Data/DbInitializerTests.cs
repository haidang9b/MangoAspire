using Mango.Core.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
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

    private readonly Mock<ILogger<DbInitializer>> _logger = new();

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

    [Fact]
    public async Task InitializeAsync_When_ASeedUserHasNoPassword_Then_SkipsItAndLogsAWarning()
    {
        // Arrange - outside Development no file supplies the passwords (SEC-CRED-001). The real
        // password validators reject an empty one.
        _userManager.Setup(m => m.CreateAsync(It.IsAny<ApplicationUser>(), ""))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "Passwords must be at least 6 characters." }));
        var seedUsers = SeedUsers();
        seedUsers.Admin.Password = "";
        var initializer = CreateInitializer(seedUsers);

        // Act
        await initializer.InitializeAsync(CancellationToken.None);

        // Assert
        _userManager.Verify(m => m.CreateAsync(It.Is<ApplicationUser>(u => u.UserName == "admin1@gmail.com"), It.IsAny<string>()), Times.Never);
        _userManager.Verify(m => m.CreateAsync(It.Is<ApplicationUser>(u => u.UserName == "customer1@gmail.com"), "Customer123*"), Times.Once);
        _logger.Verify(l => l.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("SeedUsers:Admin:Password")),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task InitializeAsync_When_TheSeedIdBelongsToAnotherUserName_Then_LeavesItAndLogsAWarning()
    {
        // Arrange - the admin was seeded once, then SeedUsers:Admin:UserName changed. Creating it
        // again would clash on the primary key and stop the provider on every start.
        _userManager.Setup(m => m.FindByIdAsync("a1111111-1111-1111-1111-111111111111"))
            .ReturnsAsync(new ApplicationUser { Id = "a1111111-1111-1111-1111-111111111111", UserName = "old-admin@gmail.com" });
        var initializer = CreateInitializer(SeedUsers());

        // Act
        await initializer.InitializeAsync(CancellationToken.None);

        // Assert
        _userManager.Verify(m => m.CreateAsync(It.Is<ApplicationUser>(u => u.UserName == "admin1@gmail.com"), It.IsAny<string>()), Times.Never);
        VerifyWarningNaming("SeedUsers:Admin");
    }

    [Fact]
    public async Task InitializeAsync_When_TheSeedUserNameBelongsToAnotherAccount_Then_LeavesItAndLogsAWarning()
    {
        // Arrange - someone registered the seed user name before the seed ran.
        _userManager.Setup(m => m.FindByNameAsync("admin1@gmail.com"))
            .ReturnsAsync(new ApplicationUser { Id = "b9999999-9999-9999-9999-999999999999", UserName = "admin1@gmail.com" });
        var initializer = CreateInitializer(SeedUsers());

        // Act
        await initializer.InitializeAsync(CancellationToken.None);

        // Assert
        _userManager.Verify(m => m.CreateAsync(It.Is<ApplicationUser>(u => u.UserName == "admin1@gmail.com"), It.IsAny<string>()), Times.Never);
        VerifyWarningNaming("SeedUsers:Admin");
    }

    private void VerifyWarningNaming(string settingKey)
        => _logger.Verify(l => l.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains(settingKey)),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);

    private DbInitializer CreateInitializer(SeedUsersOptions seedUsers)
        => new(
            _userManager.Object,
            _roleManager.Object,
            Mock.Of<IOpenIddictApplicationManager>(),
            Mock.Of<IOpenIddictScopeManager>(),
            Options.Create(seedUsers),
            Options.Create(new OpenIddictClientsOptions()),
            _logger.Object);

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
