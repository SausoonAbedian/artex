using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231081251_AddApproval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "ApprovedAt",
            table: "DraftBatches",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ApprovedById",
            table: "DraftBatches",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "TaskSources",
            columns: table => new
            {
                TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                DocumentVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                Line = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TaskSources", x => new { x.TaskId, x.DocumentVersionId, x.Line });
                table.ForeignKey(
                    name: "FK_TaskSources_DocumentVersions_DocumentVersionId",
                    column: x => x.DocumentVersionId,
                    principalTable: "DocumentVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TaskSources_Tasks_TaskId",
                    column: x => x.TaskId,
                    principalTable: "Tasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DraftBatches_ApprovedById",
            table: "DraftBatches",
            column: "ApprovedById");

        migrationBuilder.CreateIndex(
            name: "IX_TaskSources_DocumentVersionId",
            table: "TaskSources",
            column: "DocumentVersionId");

        migrationBuilder.AddForeignKey(
            name: "FK_DraftBatches_Users_ApprovedById",
            table: "DraftBatches",
            column: "ApprovedById",
            principalTable: "Users",
            principalColumn: "ArkosUserId",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Without these columns an approved batch looks unapproved, and approving it again would make its tasks twice.
        migrationBuilder.Sql("""
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM "DraftBatches" WHERE "ApprovedAt" IS NOT NULL) THEN
                    RAISE EXCEPTION 'This migration cannot be rolled back: some batches are approved.';
                END IF;
            END $$;
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_DraftBatches_Users_ApprovedById",
            table: "DraftBatches");

        migrationBuilder.DropTable(
            name: "TaskSources");

        migrationBuilder.DropIndex(
            name: "IX_DraftBatches_ApprovedById",
            table: "DraftBatches");

        migrationBuilder.DropColumn(
            name: "ApprovedAt",
            table: "DraftBatches");

        migrationBuilder.DropColumn(
            name: "ApprovedById",
            table: "DraftBatches");
    }
}
