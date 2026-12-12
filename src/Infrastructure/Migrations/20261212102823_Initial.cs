using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LocalRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261212102823_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Collections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Collections", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Documents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Sha256 = table.Column<string>(type: "TEXT", nullable: false),
                MediaType = table.Column<string>(type: "TEXT", nullable: false),
                SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: true),
                ActiveGenerationId = table.Column<Guid>(type: "TEXT", nullable: true),
                Deleting = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Documents", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "IndexVersions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                VectorCollection = table.Column<string>(type: "TEXT", nullable: false),
                Embedder = table.Column<string>(type: "TEXT", nullable: false),
                Dimensions = table.Column<int>(type: "INTEGER", nullable: false),
                IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexVersions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Sources",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                CollectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Path = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<Guid>(type: "TEXT", nullable: true),
                PendingDocumentId = table.Column<Guid>(type: "TEXT", nullable: true),
                ModifiedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sources", x => x.Id);
                table.ForeignKey(
                    name: "FK_Sources_Collections_CollectionId",
                    column: x => x.CollectionId,
                    principalTable: "Collections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Sources_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_Sources_Documents_PendingDocumentId",
                    column: x => x.PendingDocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "Generations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                DocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                IndexVersionId = table.Column<Guid>(type: "TEXT", nullable: false),
                ParserVersion = table.Column<string>(type: "TEXT", nullable: false),
                ChunkerVersion = table.Column<string>(type: "TEXT", nullable: false),
                State = table.Column<int>(type: "INTEGER", nullable: false),
                IndexedChunks = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Generations", x => x.Id);
                table.ForeignKey(
                    name: "FK_Generations_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Generations_IndexVersions_IndexVersionId",
                    column: x => x.IndexVersionId,
                    principalTable: "IndexVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Jobs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                DocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                GenerationId = table.Column<Guid>(type: "TEXT", nullable: false),
                Stage = table.Column<int>(type: "INTEGER", nullable: false),
                State = table.Column<int>(type: "INTEGER", nullable: false),
                Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                NotBefore = table.Column<long>(type: "INTEGER", nullable: false),
                LeaseUntil = table.Column<long>(type: "INTEGER", nullable: false),
                ErrorCode = table.Column<string>(type: "TEXT", nullable: true),
                UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Jobs", x => x.Id);
                table.ForeignKey(
                    name: "FK_Jobs_Generations_GenerationId",
                    column: x => x.GenerationId,
                    principalTable: "Generations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Sections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                GenerationId = table.Column<Guid>(type: "TEXT", nullable: false),
                Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                HeadingPath = table.Column<string>(type: "TEXT", nullable: false),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                TokenCount = table.Column<int>(type: "INTEGER", nullable: false),
                PageStart = table.Column<int>(type: "INTEGER", nullable: true),
                PageEnd = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sections", x => x.Id);
                table.ForeignKey(
                    name: "FK_Sections_Generations_GenerationId",
                    column: x => x.GenerationId,
                    principalTable: "Generations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "JobEvents",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                JobId = table.Column<Guid>(type: "TEXT", nullable: false),
                At = table.Column<long>(type: "INTEGER", nullable: false),
                Stage = table.Column<int>(type: "INTEGER", nullable: false),
                Code = table.Column<string>(type: "TEXT", nullable: false),
                DurationMs = table.Column<long>(type: "INTEGER", nullable: false),
                Count = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JobEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_JobEvents_Jobs_JobId",
                    column: x => x.JobId,
                    principalTable: "Jobs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Chunks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                GenerationId = table.Column<Guid>(type: "TEXT", nullable: false),
                SectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                TokenCount = table.Column<int>(type: "INTEGER", nullable: false),
                PageStart = table.Column<int>(type: "INTEGER", nullable: true),
                PageEnd = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Chunks", x => x.Id);
                table.ForeignKey(
                    name: "FK_Chunks_Sections_SectionId",
                    column: x => x.SectionId,
                    principalTable: "Sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Chunks_GenerationId_Ordinal",
            table: "Chunks",
            columns: new[] { "GenerationId", "Ordinal" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Chunks_SectionId",
            table: "Chunks",
            column: "SectionId");

        migrationBuilder.CreateIndex(
            name: "IX_Collections_Name",
            table: "Collections",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Documents_Sha256",
            table: "Documents",
            column: "Sha256",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Generations_DocumentId",
            table: "Generations",
            column: "DocumentId");

        migrationBuilder.CreateIndex(
            name: "IX_Generations_IndexVersionId",
            table: "Generations",
            column: "IndexVersionId");

        migrationBuilder.CreateIndex(
            name: "IX_IndexVersions_Embedder",
            table: "IndexVersions",
            column: "Embedder",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_JobEvents_JobId",
            table: "JobEvents",
            column: "JobId");

        migrationBuilder.CreateIndex(
            name: "IX_Jobs_GenerationId",
            table: "Jobs",
            column: "GenerationId");

        migrationBuilder.CreateIndex(
            name: "IX_Jobs_State_NotBefore",
            table: "Jobs",
            columns: new[] { "State", "NotBefore" });

        migrationBuilder.CreateIndex(
            name: "IX_Sections_GenerationId",
            table: "Sections",
            column: "GenerationId");

        migrationBuilder.CreateIndex(
            name: "IX_Sources_CollectionId_Path",
            table: "Sources",
            columns: new[] { "CollectionId", "Path" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Sources_DocumentId",
            table: "Sources",
            column: "DocumentId");

        migrationBuilder.CreateIndex(
            name: "IX_Sources_PendingDocumentId",
            table: "Sources",
            column: "PendingDocumentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Chunks");

        migrationBuilder.DropTable(
            name: "JobEvents");

        migrationBuilder.DropTable(
            name: "Sources");

        migrationBuilder.DropTable(
            name: "Sections");

        migrationBuilder.DropTable(
            name: "Jobs");

        migrationBuilder.DropTable(
            name: "Collections");

        migrationBuilder.DropTable(
            name: "Generations");

        migrationBuilder.DropTable(
            name: "Documents");

        migrationBuilder.DropTable(
            name: "IndexVersions");
    }
}
