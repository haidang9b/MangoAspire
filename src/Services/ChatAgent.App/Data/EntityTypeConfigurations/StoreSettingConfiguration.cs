using ChatAgent.App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatAgent.App.Data.EntityTypeConfigurations;

public class StoreSettingConfiguration : IEntityTypeConfiguration<StoreSetting>
{
    public void Configure(EntityTypeBuilder<StoreSetting> builder)
    {
        // Id is the upstream setting key, replicated verbatim — never generated here.
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever().HasMaxLength(100);

        builder.Property(x => x.Value).IsRequired().HasMaxLength(500);
        builder.Property(x => x.ValueType).IsRequired().HasMaxLength(20);

        // Tombstoned rather than removed, so the row keeps its source revision.
        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}
