namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Settings of <see cref="SagaTimeoutSweeper"/>, bound from the <c>SagaTimeout</c> configuration
/// section and validated at startup.
/// </summary>
public class SagaTimeoutOptions
{
    public const string SectionName = "SagaTimeout";

    /// <summary>
    /// How long a saga may wait in <see cref="CheckoutSagaState.TimeoutStatuses"/> before the sweeper
    /// times it out. A healthy checkout takes seconds.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How often the sweeper looks for stuck sagas.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Most sagas timed out per sweep, longest-waiting first; the rest wait for the next.</summary>
    public int BatchSize { get; set; } = 50;

    public bool IsValid()
        => Timeout > TimeSpan.Zero
            && SweepInterval > TimeSpan.Zero
            && BatchSize > 0;
}
