using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LocalRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261212140934_Chat : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Folder",
            table: "Collections",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateTable(
            name: "Conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                CollectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Conversations", x => x.Id);
                table.ForeignKey(
                    name: "FK_Conversations_Collections_CollectionId",
                    column: x => x.CollectionId,
                    principalTable: "Collections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Messages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ConversationId = table.Column<Guid>(type: "TEXT", nullable: false),
                Question = table.Column<string>(type: "TEXT", nullable: false),
                SearchedFor = table.Column<string>(type: "TEXT", nullable: false),
                Answer = table.Column<string>(type: "TEXT", nullable: false),
                State = table.Column<int>(type: "INTEGER", nullable: false),
                Refused = table.Column<bool>(type: "INTEGER", nullable: false),
                Problems = table.Column<string>(type: "TEXT", nullable: false),
                ErrorCode = table.Column<string>(type: "TEXT", nullable: true),
                Erased = table.Column<bool>(type: "INTEGER", nullable: false),
                RetrievalMs = table.Column<long>(type: "INTEGER", nullable: false),
                FirstTokenMs = table.Column<long>(type: "INTEGER", nullable: true),
                TotalMs = table.Column<long>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                Rating = table.Column<int>(type: "INTEGER", nullable: true),
                Note = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Messages", x => x.Id);
                table.ForeignKey(
                    name: "FK_Messages_Conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalTable: "Conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "MessageSources",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                MessageId = table.Column<Guid>(type: "TEXT", nullable: false),
                DocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                Number = table.Column<int>(type: "INTEGER", nullable: false),
                Cited = table.Column<bool>(type: "INTEGER", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Path = table.Column<string>(type: "TEXT", nullable: false),
                HeadingPath = table.Column<string>(type: "TEXT", nullable: false),
                PageStart = table.Column<int>(type: "INTEGER", nullable: true),
                PageEnd = table.Column<int>(type: "INTEGER", nullable: true),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                Tokens = table.Column<int>(type: "INTEGER", nullable: false),
                Score = table.Column<float>(type: "REAL", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MessageSources", x => x.Id);
                table.ForeignKey(
                    name: "FK_MessageSources_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_MessageSources_Messages_MessageId",
                    column: x => x.MessageId,
                    principalTable: "Messages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Conversations_CollectionId",
            table: "Conversations",
            column: "CollectionId");

        migrationBuilder.CreateIndex(
            name: "IX_Conversations_UpdatedAt",
            table: "Conversations",
            column: "UpdatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_Messages_ConversationId",
            table: "Messages",
            column: "ConversationId");

        migrationBuilder.CreateIndex(
            name: "IX_MessageSources_DocumentId",
            table: "MessageSources",
            column: "DocumentId");

        migrationBuilder.CreateIndex(
            name: "IX_MessageSources_MessageId",
            table: "MessageSources",
            column: "MessageId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MessageSources");

        migrationBuilder.DropTable(
            name: "Messages");

        migrationBuilder.DropTable(
            name: "Conversations");

        migrationBuilder.DropColumn(
            name: "Folder",
            table: "Collections");
    }
}
