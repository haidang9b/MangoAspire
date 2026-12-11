namespace ChatAgent.App.Services.Interfaces;

/// <summary>Whether the store admin has chat with the assistant turned on.</summary>
public interface IChatAvailability
{
    Task<bool> IsEnabledAsync(CancellationToken cancellationToken);
}
