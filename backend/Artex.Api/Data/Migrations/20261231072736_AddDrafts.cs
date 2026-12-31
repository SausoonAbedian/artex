using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231072736_AddDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DraftBatches",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                DocumentVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DraftBatches", x => x.Id);
                table.ForeignKey(
                    name: "FK_DraftBatches_DocumentVersions_DocumentVersionId",
                    column: x => x.DocumentVersionId,
                    principalTable: "DocumentVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DraftBatches_Projects_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DraftTasks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                Title = table.Column<string>(type: "text", nullable: false),
                Description = table.Column<string>(type: "text", nullable: false),
                SourceLine = table.Column<int>(type: "integer", nullable: false),
                EstimateHours = table.Column<decimal>(type: "numeric", nullable: true),
                Deadline = table.Column<DateOnly>(type: "date", nullable: true),
                Priority = table.Column<int>(type: "integer", nullable: true),
                Difficulty = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DraftTasks", x => x.Id);
                table.ForeignKey(
                    name: "FK_DraftTasks_DraftBatches_BatchId",
                    column: x => x.BatchId,
                    principalTable: "DraftBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DraftTasks_DraftTasks_ParentId",
                    column: x => x.ParentId,
                    principalTable: "DraftTasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DraftLinks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FromDraftId = table.Column<Guid>(type: "uuid", nullable: false),
                ToDraftId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DraftLinks", x => x.Id);
                table.ForeignKey(
                    name: "FK_DraftLinks_DraftTasks_FromDraftId",
                    column: x => x.FromDraftId,
                    principalTable: "DraftTasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DraftLinks_DraftTasks_ToDraftId",
                    column: x => x.ToDraftId,
                    principalTable: "DraftTasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DraftBatches_DocumentVersionId",
            table: "DraftBatches",
            column: "DocumentVersionId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DraftBatches_ProjectId",
            table: "DraftBatches",
            column: "ProjectId");

        migrationBuilder.CreateIndex(
            name: "IX_DraftLinks_FromDraftId_ToDraftId_Type",
            table: "DraftLinks",
            columns: new[] { "FromDraftId", "ToDraftId", "Type" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DraftLinks_ToDraftId",
            table: "DraftLinks",
            column: "ToDraftId");

        migrationBuilder.CreateIndex(
            name: "IX_DraftTasks_BatchId",
            table: "DraftTasks",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_DraftTasks_ParentId",
            table: "DraftTasks",
            column: "ParentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DraftLinks");

        migrationBuilder.DropTable(
            name: "DraftTasks");

        migrationBuilder.DropTable(
            name: "DraftBatches");
    }
}
