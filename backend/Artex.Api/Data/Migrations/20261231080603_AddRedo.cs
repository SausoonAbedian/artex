using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231080603_AddRedo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "DraftId",
            table: "AiJobs",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsRedone",
            table: "AiJobs",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "Note",
            table: "AiJobs",
            type: "text",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_AiJobs_DraftId",
            table: "AiJobs",
            column: "DraftId");

        migrationBuilder.CreateIndex(
            name: "IX_AiJobs_OneAtATime",
            table: "AiJobs",
            column: "DocumentVersionId",
            unique: true,
            filter: "\"Status\" IN (0, 1)");

        migrationBuilder.AddForeignKey(
            name: "FK_AiJobs_DraftTasks_DraftId",
            table: "AiJobs",
            column: "DraftId",
            principalTable: "DraftTasks",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_AiJobs_DraftTasks_DraftId",
            table: "AiJobs");

        migrationBuilder.DropIndex(
            name: "IX_AiJobs_DraftId",
            table: "AiJobs");

        migrationBuilder.DropIndex(
            name: "IX_AiJobs_OneAtATime",
            table: "AiJobs");

        migrationBuilder.DropColumn(
            name: "DraftId",
            table: "AiJobs");

        migrationBuilder.DropColumn(
            name: "IsRedone",
            table: "AiJobs");

        migrationBuilder.DropColumn(
            name: "Note",
            table: "AiJobs");
    }
}
