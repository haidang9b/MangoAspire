using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payments.API.Entities;

namespace Payments.API.Data.EntityTypeConfigurations;

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    /// <summary>One payment per checkout. PostgreSQL reports it as the constraint name of a violation.</summary>
    public const string CorrelationIdIndex = "ix_payments_correlation_id";

    /// <summary>One payment per order. PostgreSQL reports it as the constraint name of a violation.</summary>
    public const string OrderIdIndex = "ix_payments_order_id";

    internal const int FailureReasonMaxLength = 500;

    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).ValueGeneratedNever();

        // No precision: numeric without a scale keeps the amount exactly as sent, so a repeat's
        // amount compares equal to the recorded one.
        builder.Property(x => x.Amount);

        builder.Property(x => x.FailureReason).HasMaxLength(FailureReasonMaxLength);

        builder.HasIndex(x => x.CorrelationId).IsUnique().HasDatabaseName(CorrelationIdIndex);

        builder.HasIndex(x => x.OrderId).IsUnique().HasDatabaseName(OrderIdIndex);
    }
}
