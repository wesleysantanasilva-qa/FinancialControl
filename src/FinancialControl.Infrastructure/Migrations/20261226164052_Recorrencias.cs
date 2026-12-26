using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Recorrencias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AjustadaManualmente",
                table: "Despesas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MesOcorrencia",
                table: "Despesas",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecorrenciaId",
                table: "Despesas",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AjustadaManualmente",
                table: "Compras",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MesOcorrencia",
                table: "Compras",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecorrenciaId",
                table: "Compras",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Recorrencias",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UsuarioId = table.Column<string>(type: "text", nullable: false),
                    Tipo = table.Column<int>(type: "integer", nullable: false),
                    Descricao = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CategoriaId = table.Column<Guid>(type: "uuid", nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    DiaDoMes = table.Column<int>(type: "integer", nullable: false),
                    Inicio = table.Column<DateOnly>(type: "date", nullable: false),
                    Fim = table.Column<DateOnly>(type: "date", nullable: true),
                    CartaoId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recorrencias", x => x.Id);
                    table.CheckConstraint("CK_Recorrencias_DiaDoMes", "\"DiaDoMes\" BETWEEN 1 AND 31");
                    table.CheckConstraint("CK_Recorrencias_Fim", "\"Fim\" IS NULL OR \"Fim\" >= \"Inicio\"");
                    table.CheckConstraint("CK_Recorrencias_Valor", "\"Valor\" >= 0.01");
                    table.ForeignKey(
                        name: "FK_Recorrencias_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Recorrencias_Cartoes_CartaoId",
                        column: x => x.CartaoId,
                        principalTable: "Cartoes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Recorrencias_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Despesas_RecorrenciaId_MesOcorrencia",
                table: "Despesas",
                columns: new[] { "RecorrenciaId", "MesOcorrencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Compras_RecorrenciaId_MesOcorrencia",
                table: "Compras",
                columns: new[] { "RecorrenciaId", "MesOcorrencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_CartaoId",
                table: "Recorrencias",
                column: "CartaoId");

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_CategoriaId",
                table: "Recorrencias",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_Recorrencias_UsuarioId",
                table: "Recorrencias",
                column: "UsuarioId");

            migrationBuilder.AddForeignKey(
                name: "FK_Compras_Recorrencias_RecorrenciaId",
                table: "Compras",
                column: "RecorrenciaId",
                principalTable: "Recorrencias",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Despesas_Recorrencias_RecorrenciaId",
                table: "Despesas",
                column: "RecorrenciaId",
                principalTable: "Recorrencias",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Compras_Recorrencias_RecorrenciaId",
                table: "Compras");

            migrationBuilder.DropForeignKey(
                name: "FK_Despesas_Recorrencias_RecorrenciaId",
                table: "Despesas");

            migrationBuilder.DropTable(
                name: "Recorrencias");

            migrationBuilder.DropIndex(
                name: "IX_Despesas_RecorrenciaId_MesOcorrencia",
                table: "Despesas");

            migrationBuilder.DropIndex(
                name: "IX_Compras_RecorrenciaId_MesOcorrencia",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "AjustadaManualmente",
                table: "Despesas");

            migrationBuilder.DropColumn(
                name: "MesOcorrencia",
                table: "Despesas");

            migrationBuilder.DropColumn(
                name: "RecorrenciaId",
                table: "Despesas");

            migrationBuilder.DropColumn(
                name: "AjustadaManualmente",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "MesOcorrencia",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "RecorrenciaId",
                table: "Compras");
        }
    }
}
