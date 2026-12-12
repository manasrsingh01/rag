using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LocalRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261212124009_KeywordSearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_IndexVersions_Embedder",
            table: "IndexVersions");

        migrationBuilder.AddColumn<string>(
            name: "Recipe",
            table: "IndexVersions",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<bool>(
            name: "Retired",
            table: "IndexVersions",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "IX_IndexVersions_IsActive",
            table: "IndexVersions",
            column: "IsActive",
            unique: true,
            filter: "\"IsActive\" = 1");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_IndexVersions_IsActive",
            table: "IndexVersions");

        migrationBuilder.DropColumn(
            name: "Recipe",
            table: "IndexVersions");

        migrationBuilder.DropColumn(
            name: "Retired",
            table: "IndexVersions");

        migrationBuilder.CreateIndex(
            name: "IX_IndexVersions_Embedder",
            table: "IndexVersions",
            column: "Embedder",
            unique: true);
    }
}
