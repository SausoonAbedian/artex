using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231064012_AddProjects : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Projects",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                EstimateOn = table.Column<bool>(type: "boolean", nullable: false),
                DeadlineOn = table.Column<bool>(type: "boolean", nullable: false),
                PriorityOn = table.Column<bool>(type: "boolean", nullable: false),
                TimeSpentOn = table.Column<bool>(type: "boolean", nullable: false),
                DifficultyOn = table.Column<bool>(type: "boolean", nullable: false),
                CreatedById = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Projects", x => x.Id);
                table.ForeignKey(
                    name: "FK_Projects_Users_CreatedById",
                    column: x => x.CreatedById,
                    principalTable: "Users",
                    principalColumn: "ArkosUserId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Projects_CreatedById",
            table: "Projects",
            column: "CreatedById");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Projects");
    }
}
