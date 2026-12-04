using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orders.API.Data.Migrations
{
    /// <summary>
    /// Turns Orders' own <c>integration_event_log_entry</c> table into the shared
    /// <c>outbox_messages</c> table in place (REL-OUTBOX-001), instead of dropping it and creating a
    /// duplicate. Hand-edited: the scaffolded version dropped the table.
    /// </summary>
    public partial class MoveIntegrationEventLogToOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_integration_event_log_entry",
                table: "integration_event_log_entry");

            migrationBuilder.RenameTable(
                name: "integration_event_log_entry",
                newName: "outbox_messages");

            migrationBuilder.RenameColumn(
                name: "event_id",
                table: "outbox_messages",
                newName: "id");

            migrationBuilder.RenameColumn(
                name: "event_type_name",
                table: "outbox_messages",
                newName: "event_type");

            migrationBuilder.RenameColumn(
                name: "creation_time",
                table: "outbox_messages",
                newName: "created_at");

            migrationBuilder.AlterColumn<string>(
                name: "event_type",
                table: "outbox_messages",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "content",
                table: "outbox_messages",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<Guid>(
                name: "transaction_id",
                table: "outbox_messages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<int>(
                name: "state",
                table: "outbox_messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "attempts",
                table: "outbox_messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "next_attempt_at",
                table: "outbox_messages",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "published_at",
                table: "outbox_messages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_error",
                table: "outbox_messages",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "concurrency_stamp",
                table: "outbox_messages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Existing rows were already published inline by the old IntegrationEventService (or
            // lost when that failed). Mark them Published (2) so the relay never replays an old
            // saga step; pruning removes them after the retention period.
            migrationBuilder.Sql(
                "UPDATE outbox_messages SET state = 2, attempts = 1, next_attempt_at = created_at, published_at = created_at;");

            // Guid.Empty was the old "no transaction" marker.
            migrationBuilder.Sql(
                "UPDATE outbox_messages SET transaction_id = NULL WHERE transaction_id = '00000000-0000-0000-0000-000000000000';");

            migrationBuilder.AddPrimaryKey(
                name: "pk_outbox_messages",
                table: "outbox_messages",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_state_created_at",
                table: "outbox_messages",
                columns: new[] { "state", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_state_created_at",
                table: "outbox_messages");

            migrationBuilder.DropPrimaryKey(
                name: "pk_outbox_messages",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "state",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "attempts",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "next_attempt_at",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "published_at",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "last_error",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "concurrency_stamp",
                table: "outbox_messages");

            migrationBuilder.Sql(
                "UPDATE outbox_messages SET transaction_id = '00000000-0000-0000-0000-000000000000' WHERE transaction_id IS NULL;");

            migrationBuilder.AlterColumn<Guid>(
                name: "transaction_id",
                table: "outbox_messages",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            // A redacted payload cannot be restored; the old table required one.
            migrationBuilder.Sql(
                "UPDATE outbox_messages SET content = '{}' WHERE content IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "content",
                table: "outbox_messages",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "event_type",
                table: "outbox_messages",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(512)",
                oldMaxLength: 512);

            migrationBuilder.RenameColumn(
                name: "created_at",
                table: "outbox_messages",
                newName: "creation_time");

            migrationBuilder.RenameColumn(
                name: "event_type",
                table: "outbox_messages",
                newName: "event_type_name");

            migrationBuilder.RenameColumn(
                name: "id",
                table: "outbox_messages",
                newName: "event_id");

            migrationBuilder.RenameTable(
                name: "outbox_messages",
                newName: "integration_event_log_entry");

            migrationBuilder.AddPrimaryKey(
                name: "pk_integration_event_log_entry",
                table: "integration_event_log_entry",
                column: "event_id");
        }
    }
}
