using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231064709_AddHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "History",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Time = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ItemType = table.Column<string>(type: "text", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(type: "text", nullable: false),
                OldValue = table.Column<JsonElement>(type: "jsonb", nullable: true),
                NewValue = table.Column<JsonElement>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_History", x => x.Id);
                table.ForeignKey(
                    name: "FK_History_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "ArkosUserId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_History_ItemId_Time",
            table: "History",
            columns: new[] { "ItemId", "Time" });

        migrationBuilder.CreateIndex(
            name: "IX_History_UserId",
            table: "History",
            column: "UserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "History");
    }
}
