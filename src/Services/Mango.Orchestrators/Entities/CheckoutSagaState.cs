using Mango.Core.Domain;

namespace Mango.Orchestrators.Entities;

public class CheckoutSagaState : EntityBase<Guid>
{
    /// <summary>
    /// Statuses after which the saga takes no further step. The partial unique index on
    /// <see cref="CartId"/> (see <c>SagaDbContext</c>) is built from this list, so changing it
    /// needs a migration.
    /// </summary>
    public static readonly OrderStatus[] TerminalStatuses =
        [OrderStatus.StockReservedFailed, OrderStatus.Failed, OrderStatus.Completed, OrderStatus.PaymentFailed];

    public Guid CartId { get; set; }

    /// <summary>
    /// Id of the <c>CartCheckedOutEvent</c> that started the saga. Unique, so a redelivery cannot
    /// start a second saga. Null on rows created before REL-SAGA-001.
    /// </summary>
    public Guid? SourceEventId { get; set; }

    public Guid? OrderId { get; set; }

    public string UserId { get; set; } = null!;

    public DateTime UpdatedDate { get; set; }

    public string ContextData { get; set; } = null!;

    public OrderStatus StatusId { get; set; }

    /// <summary>
    /// Optimistic concurrency token, mapped to the PostgreSQL <c>xmin</c> system column: a save
    /// based on a stale read fails instead of overwriting another delivery's transition.
    /// </summary>
    public uint Version { get; set; }
}
