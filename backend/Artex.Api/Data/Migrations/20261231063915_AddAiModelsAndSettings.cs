using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231063915_AddAiModelsAndSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AiModels",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiModels", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AiSettings",
            columns: table => new
            {
                Job = table.Column<string>(type: "text", nullable: false),
                ModelId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiSettings", x => x.Job);
                table.ForeignKey(
                    name: "FK_AiSettings_AiModels_ModelId",
                    column: x => x.ModelId,
                    principalTable: "AiModels",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.InsertData(
            table: "AiModels",
            columns: new[] { "Id", "Name" },
            values: new object[,]
            {
                { new Guid("019b7281-6c00-7a51-9c1e-5d0b6f3a2e01"), "claude-haiku-5-5" },
                { new Guid("019b7281-6c00-7a51-9c1e-5d0b6f3a2e02"), "claude-sonnet-5-6" }
            });

        migrationBuilder.InsertData(
            table: "AiSettings",
            columns: new[] { "Job", "ModelId" },
            values: new object[,]
            {
                { "Drafting", new Guid("019b7281-6c00-7a51-9c1e-5d0b6f3a2e02") },
                { "RequirementsCheck", new Guid("019b7281-6c00-7a51-9c1e-5d0b6f3a2e01") }
            });

        migrationBuilder.CreateIndex(
            name: "IX_AiModels_Name",
            table: "AiModels",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AiSettings_ModelId",
            table: "AiSettings",
            column: "ModelId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AiSettings");

        migrationBuilder.DropTable(
            name: "AiModels");
    }
}
