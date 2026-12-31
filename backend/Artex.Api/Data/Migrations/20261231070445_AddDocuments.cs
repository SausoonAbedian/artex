using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231070445_AddDocuments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Documents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Documents", x => x.Id);
                table.ForeignKey(
                    name: "FK_Documents_Projects_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DocumentVersions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                FileName = table.Column<string>(type: "text", nullable: false),
                FileType = table.Column<int>(type: "integer", nullable: false),
                UploadedById = table.Column<Guid>(type: "uuid", nullable: false),
                UploadedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentVersions", x => x.Id);
                table.ForeignKey(
                    name: "FK_DocumentVersions_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentVersions_Users_UploadedById",
                    column: x => x.UploadedById,
                    principalTable: "Users",
                    principalColumn: "ArkosUserId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Documents_ProjectId",
            table: "Documents",
            column: "ProjectId");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentVersions_DocumentId_Number",
            table: "DocumentVersions",
            columns: new[] { "DocumentId", "Number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DocumentVersions_UploadedById",
            table: "DocumentVersions",
            column: "UploadedById");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DocumentVersions");

        migrationBuilder.DropTable(
            name: "Documents");
    }
}
