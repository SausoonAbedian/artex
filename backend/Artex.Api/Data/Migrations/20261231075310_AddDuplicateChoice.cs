using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231075310_AddDuplicateChoice : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DuplicateChoice",
            table: "DraftTasks",
            type: "integer",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DuplicateChoice",
            table: "DraftTasks");
    }
}
