using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Globalization;

namespace Products.API.Data.EntityTypeConfigurations;

/// <remarks>
/// <c>settings</c> is a sync source: ChatAgent.App consumes it (the <c>chat.enabled</c> switch).
/// </remarks>
public class SettingConfiguration : IEntityTypeConfiguration<Setting>
{
    public void Configure(EntityTypeBuilder<Setting> builder)
    {
        builder.ToTable("settings");

        builder.HasKey(x => x.Key);

        builder.Property(x => x.Key)
            .HasMaxLength(100);

        // Npgsql maps a uint row version to the xmin system column: no physical column is added.
        builder.Property(x => x.Version)
            .IsRowVersion();

        builder.Property(x => x.Value)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(x => x.ValueType)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.HasData(
            new Setting
            {
                Key = SettingKeys.ReorderThreshold,
                Value = SettingKeys.DefaultReorderThreshold.ToString(CultureInfo.InvariantCulture),
                ValueType = SettingValueType.Integer
            },
            new Setting
            {
                Key = SettingKeys.ChatEnabled,
                Value = "true",
                ValueType = SettingValueType.Boolean
            });
    }
}
