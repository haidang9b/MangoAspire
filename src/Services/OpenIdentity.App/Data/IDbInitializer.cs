namespace OpenIdentity.App.Data;

public interface IDbInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken);
}
