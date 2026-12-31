using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231065612_AddTaskLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TaskLinks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FromTaskId = table.Column<Guid>(type: "uuid", nullable: false),
                ToTaskId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TaskLinks", x => x.Id);
                table.ForeignKey(
                    name: "FK_TaskLinks_Tasks_FromTaskId",
                    column: x => x.FromTaskId,
                    principalTable: "Tasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TaskLinks_Tasks_ToTaskId",
                    column: x => x.ToTaskId,
                    principalTable: "Tasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TaskLinks_FromTaskId_ToTaskId_Type",
            table: "TaskLinks",
            columns: new[] { "FromTaskId", "ToTaskId", "Type" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TaskLinks_ToTaskId",
            table: "TaskLinks",
            column: "ToTaskId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TaskLinks");
    }
}
