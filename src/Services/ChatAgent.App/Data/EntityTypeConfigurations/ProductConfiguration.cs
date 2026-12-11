using ChatAgent.App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatAgent.App.Data.EntityTypeConfigurations;

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        // Id is the upstream Products.API key, replicated verbatim — never generated here.
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.Description)
            .IsRequired();

        builder.Property(x => x.CategoryName)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(x => x.ImageUrl)
            .IsRequired();

        builder.Property(x => x.Price)
            .HasPrecision(18, 2);

        builder.Property(x => x.UpdatedAt)
            .IsRequired();

        // Deleted products are tombstoned rather than removed so the row keeps its source
        // revision. Filtering globally means no read path (ProductsPlugin, RelevanceGuard)
        // has to remember to exclude them; the sync handler opts out with IgnoreQueryFilters()
        // so a later live event upstream can resurrect the row.
        builder.HasQueryFilter(x => !x.IsDeleted);

        builder.HasIndex(x => x.CategoryName);
        builder.HasIndex(x => x.CatalogTypeId);
    }
}
