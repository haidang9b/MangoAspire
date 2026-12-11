using Duende.IdentityModel;
using Identity.API.Models;
using Mango.Core.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace Identity.API.Initializer;

public class DBInitializer : IDBInitializer
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly SeedUsersOptions _seedUsers;
    private readonly ILogger<DBInitializer> _logger;

    public DBInitializer(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        IOptions<SeedUsersOptions> seedUsers,
        ILogger<DBInitializer> logger)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _seedUsers = seedUsers.Value;
        _logger = logger;
    }

    public async Task InitializesAsync()
    {
        var admin = _seedUsers.Admin;
        var customer = _seedUsers.Customer;

        // Every start creates whatever is missing, so an account skipped for want of a password is
        // created once an operator sets one. Returning as soon as the Admin role existed never did.
        if (!await _roleManager.RoleExistsAsync(admin.Role))
        {
            await _roleManager.CreateAsync(new IdentityRole(admin.Role));
        }

        if (!await _roleManager.RoleExistsAsync(customer.Role))
        {
            await _roleManager.CreateAsync(new IdentityRole(customer.Role));
        }

        await CreateSeedUserAsync(admin, nameof(SeedUsersOptions.Admin));
        await CreateSeedUserAsync(customer, nameof(SeedUsersOptions.Customer));
    }

    private async Task CreateSeedUserAsync(SeedUserOptions seedUser, string account)
    {
        // An existing account is never touched, and only a missing one warns about its password. It
        // is looked up by both keys: an Id or a user name that already belongs to a different
        // account means the settings no longer match the database (a renamed seed user, or the
        // name registered by someone else); creating it would clash on a key and stop the provider
        // on every start.
        var byName = await _userManager.FindByNameAsync(seedUser.UserName);
        var byId = await _userManager.FindByIdAsync(seedUser.Id);
        if (byName is not null && string.Equals(byName.Id, seedUser.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (byName is not null || byId is not null)
        {
            _logger.LogWarning(
                "Seed user {UserName} was not created: its Id or user name already belongs to another account. Check {SettingKey}.",
                seedUser.UserName, $"{SeedUsersOptions.SectionName}:{account}");
            return;
        }

        // The passwords live in appsettings.Development.json only (SEC-CRED-001), so elsewhere the
        // account is not created until an operator sets one.
        if (string.IsNullOrWhiteSpace(seedUser.Password))
        {
            _logger.LogWarning(
                "Seed user {UserName} was not created: {SettingKey} is not set.",
                seedUser.UserName, $"{SeedUsersOptions.SectionName}:{account}:Password");
            return;
        }

        var user = new ApplicationUser
        {
            Id = seedUser.Id,
            UserName = seedUser.UserName,
            Email = seedUser.Email,
            EmailConfirmed = true,
            PhoneNumber = seedUser.PhoneNumber,
            FirstName = seedUser.FirstName,
            LastName = seedUser.LastName
        };

        // Now that this runs on every start, a rejected password must stop it here rather than fail
        // obscurely in AddToRoleAsync for a user that was never saved.
        var result = await _userManager.CreateAsync(user, seedUser.Password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create seed user '{seedUser.UserName}': {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        await _userManager.AddToRoleAsync(user, seedUser.Role);

        await _userManager.AddClaimsAsync(user, new Claim[]
        {
            new Claim(JwtClaimTypes.Name, seedUser.FullName),
            new Claim(JwtClaimTypes.GivenName, seedUser.FirstName),
            new Claim(JwtClaimTypes.FamilyName, seedUser.LastName),
            new Claim(JwtClaimTypes.Role, seedUser.Role),
        });
    }
}
