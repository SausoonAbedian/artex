using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artex.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261231065954_AddTaskStatus : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Accepted",
            table: "Tasks",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "CancelReason",
            table: "Tasks",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Status",
            table: "Tasks",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "SupersededById",
            table: "Tasks",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SupersededReason",
            table: "Tasks",
            type: "text",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Tasks_SupersededById",
            table: "Tasks",
            column: "SupersededById");

        migrationBuilder.AddForeignKey(
            name: "FK_Tasks_Tasks_SupersededById",
            table: "Tasks",
            column: "SupersededById",
            principalTable: "Tasks",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Tasks_Tasks_SupersededById",
            table: "Tasks");

        migrationBuilder.DropIndex(
            name: "IX_Tasks_SupersededById",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "Accepted",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "CancelReason",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "Status",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "SupersededById",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "SupersededReason",
            table: "Tasks");
    }
}
