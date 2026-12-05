using System.Security.Cryptography;
using System.Text;

namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Message ids for the commands (and the <c>CheckoutFailedEvent</c>) the saga publishes. Each id is a
/// name-based (RFC 4122 version 5) GUID with the saga's <c>CorrelationId</c> as namespace and a fixed
/// step name, so a republished command keeps its id and the consumer's processed-message check drops it.
/// </summary>
/// <remarks>Never rename a step: commands already in flight would stop matching.</remarks>
public static class SagaCommandId
{
    public const string CreateOrder = "create-order";
    public const string ReserveStock = "reserve-stock";
    public const string CreatePayment = "create-payment";
    public const string CompleteOrder = "complete-order";
    public const string CancelOrder = "cancel-order";
    public const string ReleaseStock = "release-stock";

    /// <summary>The saga's <c>CheckoutFailedEvent</c>, which ShoppingCart de-duplicates on its id.</summary>
    public const string CheckoutFailed = "checkout-failed";

    public static Guid For(Guid correlationId, string step)
    {
        var name = Encoding.UTF8.GetBytes(step);
        var input = new byte[16 + name.Length];
        correlationId.TryWriteBytes(input.AsSpan(0, 16), bigEndian: true, out _);
        name.CopyTo(input, 16);

        // SHA-1 is what RFC 4122 specifies for version 5; it only derives an id here, it protects nothing.
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(input, hash);

        hash[6] = (byte)((hash[6] & 0x0F) | 0x50); // version 5
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(hash[..16], bigEndian: true);
    }
}
