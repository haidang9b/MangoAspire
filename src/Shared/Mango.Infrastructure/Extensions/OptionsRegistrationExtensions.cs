using Mango.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Mango.Infrastructure.Extensions;

/// <summary>
/// Registrations for the options types several services share, validated when the host starts so a
/// missing or malformed setting stops the service with a message naming the key.
/// </summary>
/// <remarks>
/// They bind from the <paramref name="configuration"/> passed in rather than with
/// <c>BindConfiguration</c>, because their callers already receive it and the unit tests that drive
/// those callers build a container with no <see cref="IConfiguration"/> registered.
/// </remarks>
public static class OptionsRegistrationExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        /// Binds and validates <see cref="ServiceUrlsOptions"/> once, however many registrations of a
        /// service ask for it (the JWT authority and each Refit client read it).
        /// </summary>
        public IServiceCollection AddServiceUrlsOptions(IConfiguration configuration)
        {
            if (services.Any(descriptor => descriptor.ServiceType == typeof(ServiceUrlsOptionsRegistration)))
            {
                return services;
            }

            services.AddSingleton<ServiceUrlsOptionsRegistration>();
            services.AddOptions<ServiceUrlsOptions>()
                .Bind(configuration.GetSection(ServiceUrlsOptions.SectionName))
                .ValidateDataAnnotations()
                .ValidateOnStart();

            return services;
        }

        /// <summary>
        /// Binds and validates <see cref="SeedUsersOptions"/>, the seed accounts both identity
        /// providers create; <see cref="SeedUsersOptions.Validate"/> names each missing field by its
        /// full key, such as <c>SeedUsers:Admin:Password</c>.
        /// </summary>
        public IServiceCollection AddSeedUsersOptions(IConfiguration configuration)
        {
            services.AddOptions<SeedUsersOptions>()
                .Bind(configuration.GetSection(SeedUsersOptions.SectionName))
                .ValidateDataAnnotations()
                .ValidateOnStart();

            return services;
        }
    }

    /// <summary>Marks that <c>AddServiceUrlsOptions</c> already ran on a container.</summary>
    private sealed class ServiceUrlsOptionsRegistration;
}
