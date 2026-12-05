using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Orders.API.Data.EntityTypeConfigurations;

public class OrderHeaderEntityConfiguration : IEntityTypeConfiguration<OrderHeader>
{
    public void Configure(EntityTypeBuilder<OrderHeader> builder)
    {
        builder.Property(e => e.CardLast4).HasMaxLength(4);
    }
}
