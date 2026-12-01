using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddB13CompanyAiDocChunks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            migrationBuilder.CreateTable(
                name: "company_ai_doc_chunks",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    doc_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vault_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    chunk_index = table.Column<int>(type: "integer", nullable: false),
                    chunk_text = table.Column<string>(type: "text", nullable: false),
                    token_count = table.Column<int>(type: "integer", nullable: false),
                    embedding = table.Column<Vector>(type: "vector(1536)", nullable: false),
                    metadata = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    embedding_model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_company_ai_doc_chunks", x => x.id);
                    table.ForeignKey(
                        name: "FK_company_ai_doc_chunks_company_ai_knowledge_docs_doc_id",
                        column: x => x.doc_id,
                        principalTable: "company_ai_knowledge_docs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_company_ai_doc_chunks_company_ai_vaults_vault_id",
                        column: x => x.vault_id,
                        principalTable: "company_ai_vaults",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_company_ai_doc_chunks_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_doc_chunks_doc_id",
                table: "company_ai_doc_chunks",
                column: "doc_id");

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_doc_chunks_embedding",
                table: "company_ai_doc_chunks",
                column: "embedding")
                .Annotation("Npgsql:IndexMethod", "hnsw")
                .Annotation("Npgsql:IndexOperators", new[] { "vector_cosine_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_doc_chunks_org_id_doc_id",
                table: "company_ai_doc_chunks",
                columns: new[] { "org_id", "doc_id" });

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_doc_chunks_vault_id",
                table: "company_ai_doc_chunks",
                column: "vault_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "company_ai_doc_chunks");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:vector", ",,");
        }
    }
}
