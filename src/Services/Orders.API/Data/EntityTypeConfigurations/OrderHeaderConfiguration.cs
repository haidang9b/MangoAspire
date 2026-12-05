using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Orders.API.Data.EntityTypeConfigurations;

public class OrderHeaderConfiguration : IEntityTypeConfiguration<OrderHeader>
{
    public void Configure(EntityTypeBuilder<OrderHeader> builder)
    {
        // GetUserOrders and GetOrderById filter by user; without this they scan the table.
        builder.HasIndex(x => x.UserId);
    }
}
