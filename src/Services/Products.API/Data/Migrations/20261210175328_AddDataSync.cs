using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mango.Services.Products.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDataSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Expand only: nothing is dropped. EF also scaffolded an empty UpdateData for every
            // seeded product and catalog type, which scripts as invalid SQL ("UPDATE ... SET WHERE");
            // they were removed, since the new columns' defaults already equal the seeded values.
            migrationBuilder.AddColumn<bool>(
                name: "is_deleted",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "revision",
                table: "products",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "is_deleted",
                table: "catalog_types",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "revision",
                table: "catalog_types",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "sync_epoch",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    epoch = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sync_epoch", x => x.id);
                });

            // The single epoch row; the column default generates the epoch, so a recreated
            // database gets a new one.
            migrationBuilder.Sql("INSERT INTO sync_epoch (id) VALUES (1) ON CONFLICT DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sync_epoch");

            migrationBuilder.DropColumn(
                name: "is_deleted",
                table: "products");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "products");

            migrationBuilder.DropColumn(
                name: "is_deleted",
                table: "catalog_types");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "catalog_types");
        }
    }
}
