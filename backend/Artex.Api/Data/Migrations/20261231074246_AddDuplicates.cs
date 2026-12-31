using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231074246_AddDuplicates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "LooksLikeTaskId",
            table: "DraftTasks",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MatchCertainty",
            table: "DraftTasks",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MatchReason",
            table: "DraftTasks",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "DuplicatesChecked",
            table: "DraftBatches",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "IX_DraftTasks_LooksLikeTaskId",
            table: "DraftTasks",
            column: "LooksLikeTaskId");

        migrationBuilder.AddForeignKey(
            name: "FK_DraftTasks_Tasks_LooksLikeTaskId",
            table: "DraftTasks",
            column: "LooksLikeTaskId",
            principalTable: "Tasks",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_DraftTasks_Tasks_LooksLikeTaskId",
            table: "DraftTasks");

        migrationBuilder.DropIndex(
            name: "IX_DraftTasks_LooksLikeTaskId",
            table: "DraftTasks");

        migrationBuilder.DropColumn(
            name: "LooksLikeTaskId",
            table: "DraftTasks");

        migrationBuilder.DropColumn(
            name: "MatchCertainty",
            table: "DraftTasks");

        migrationBuilder.DropColumn(
            name: "MatchReason",
            table: "DraftTasks");

        migrationBuilder.DropColumn(
            name: "DuplicatesChecked",
            table: "DraftBatches");
    }
}
