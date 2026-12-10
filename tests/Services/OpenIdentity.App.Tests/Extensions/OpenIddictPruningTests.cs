using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenIddict.Quartz;
using OpenIdentity.App.Extensions;
using Quartz;
using Shouldly;

namespace OpenIdentity.App.Tests.Extensions;

/// <summary>
/// PERF-API-001: the project referenced OpenIddict.Quartz and Quartz.Extensions.Hosting, but nothing
/// registered them, so expired and revoked tokens and authorizations were never pruned.
/// </summary>
public class OpenIddictPruningTests
{
    [Fact]
    public void AddOpenIdentityServices_When_Registered_Then_SchedulesOpenIddictsPruningJob()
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
        var quartz = provider.GetRequiredService<IOptions<QuartzOptions>>().Value;

        // Assert - the job, its trigger, and the hosted service that runs the scheduler.
        quartz.JobDetails.ShouldContain(job => job.Key.Equals(OpenIddictQuartzJob.Identity));
        quartz.Triggers.ShouldContain(trigger => trigger.JobKey.Equals(OpenIddictQuartzJob.Identity));
        builder.Services.ShouldContain(d => d.ServiceType == typeof(IHostedService)
            && d.ImplementationType != null && d.ImplementationType.Name == "QuartzHostedService");
    }
}
