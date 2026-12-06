using System.ComponentModel.DataAnnotations;

namespace EventBus.RabbitMQ;

/// <summary>Validates that a <see cref="TimeSpan"/> option is greater than zero.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class PositiveTimeSpanAttribute : RangeAttribute
{
    public PositiveTimeSpanAttribute()
        : base(typeof(TimeSpan), "00:00:00.001", "10675199.02:48:05.4775807")
    {
        // The limits are written in the invariant "c" format, whatever the service's culture.
        ParseLimitsInInvariantCulture = true;
    }
}
