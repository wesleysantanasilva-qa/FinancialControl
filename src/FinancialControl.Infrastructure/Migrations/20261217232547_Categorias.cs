using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Categorias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Categorias",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UsuarioId = table.Column<string>(type: "text", nullable: true),
                    Nome = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NomeNormalizado = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Tipo = table.Column<int>(type: "integer", nullable: false),
                    Padrao = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Categorias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Categorias_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Categorias",
                columns: new[] { "Id", "Nome", "NomeNormalizado", "Padrao", "Tipo", "UsuarioId" },
                values: new object[,]
                {
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000001"), "Salário", "SALÁRIO", true, 1, null },
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000002"), "Outras receitas", "OUTRAS RECEITAS", true, 1, null },
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000003"), "Moradia", "MORADIA", true, 2, null },
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000004"), "Alimentação", "ALIMENTAÇÃO", true, 2, null },
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000005"), "Transporte", "TRANSPORTE", true, 2, null },
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000006"), "Saúde", "SAÚDE", true, 2, null },
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000007"), "Lazer", "LAZER", true, 2, null },
                    { new Guid("0b6f4b3e-0001-4c3a-9a10-000000000008"), "Educação", "EDUCAÇÃO", true, 2, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Categorias_UsuarioId_Tipo_NomeNormalizado",
                table: "Categorias",
                columns: new[] { "UsuarioId", "Tipo", "NomeNormalizado" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Categorias");
        }
    }
}
