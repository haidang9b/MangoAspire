using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Globalization;

namespace Products.API.Data.EntityTypeConfigurations;

/// <remarks>
/// <c>settings</c> is deliberately absent from Debezium's table include list
/// (<c>init-configs/products/application.properties</c>): it is local configuration, not
/// catalogue data, and no other service consumes it.
/// </remarks>
public class SettingConfiguration : IEntityTypeConfiguration<Setting>
{
    public void Configure(EntityTypeBuilder<Setting> builder)
    {
        builder.ToTable("settings");

        builder.HasKey(x => x.Key);

        builder.Property(x => x.Key)
            .HasMaxLength(100);

        builder.Property(x => x.Value)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(x => x.ValueType)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.HasData(new Setting
        {
            Key = SettingKeys.ReorderThreshold,
            Value = SettingKeys.DefaultReorderThreshold.ToString(CultureInfo.InvariantCulture),
            ValueType = SettingValueType.Integer
        });
    }
}
