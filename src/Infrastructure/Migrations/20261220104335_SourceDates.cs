using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LocalRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261220104335_SourceDates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "Changed",
            table: "MessageSources",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Changed",
            table: "MessageSources");
    }
}
