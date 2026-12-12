using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LocalRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261212190850_FormatsAndSync : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "MissingSince",
            table: "Sources",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Filter",
            table: "Messages",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<bool>(
            name: "Watch",
            table: "Collections",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "IgnoredFiles",
            columns: table => new
            {
                CollectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                PathHash = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IgnoredFiles", x => new { x.CollectionId, x.PathHash });
                table.ForeignKey(
                    name: "FK_IgnoredFiles_Collections_CollectionId",
                    column: x => x.CollectionId,
                    principalTable: "Collections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SourceTags",
            columns: table => new
            {
                SourceId = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SourceTags", x => new { x.SourceId, x.Name });
                table.ForeignKey(
                    name: "FK_SourceTags_Sources_SourceId",
                    column: x => x.SourceId,
                    principalTable: "Sources",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IgnoredFiles");

        migrationBuilder.DropTable(
            name: "SourceTags");

        migrationBuilder.DropColumn(
            name: "MissingSince",
            table: "Sources");

        migrationBuilder.DropColumn(
            name: "Filter",
            table: "Messages");

        migrationBuilder.DropColumn(
            name: "Watch",
            table: "Collections");
    }
}
