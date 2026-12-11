using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShoppingCart.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSyncReplicaColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "source_epoch",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "source_revision",
                table: "products",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "source_epoch",
                table: "products");

            migrationBuilder.DropColumn(
                name: "source_revision",
                table: "products");
        }
    }
}
