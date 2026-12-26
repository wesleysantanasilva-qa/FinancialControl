using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PagamentosFatura : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PagamentosFatura",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UsuarioId = table.Column<string>(type: "text", nullable: false),
                    CartaoId = table.Column<Guid>(type: "uuid", nullable: false),
                    MesFatura = table.Column<DateOnly>(type: "date", nullable: false),
                    DataPagamento = table.Column<DateOnly>(type: "date", nullable: false),
                    ValorPago = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PagamentosFatura", x => x.Id);
                    table.CheckConstraint("CK_PagamentosFatura_MesFatura", "EXTRACT(DAY FROM \"MesFatura\") = 1");
                    table.CheckConstraint("CK_PagamentosFatura_ValorPago", "\"ValorPago\" >= 0.01");
                    table.ForeignKey(
                        name: "FK_PagamentosFatura_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PagamentosFatura_Cartoes_CartaoId",
                        column: x => x.CartaoId,
                        principalTable: "Cartoes",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PagamentosFatura_CartaoId_MesFatura",
                table: "PagamentosFatura",
                columns: new[] { "CartaoId", "MesFatura" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PagamentosFatura_UsuarioId_MesFatura",
                table: "PagamentosFatura",
                columns: new[] { "UsuarioId", "MesFatura" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Sem a tabela de pagamentos nada mais destrava as parcelas: as das faturas pagas voltam a ficar livres.
            migrationBuilder.Sql("""
                UPDATE "Parcelas" AS p SET "Travada" = FALSE
                FROM "Compras" AS c, "PagamentosFatura" AS pf
                WHERE p."CompraId" = c."Id"
                  AND c."CartaoId" = pf."CartaoId"
                  AND date_trunc('month', p."Vencimento")::date = pf."MesFatura";
                """);

            migrationBuilder.DropTable(
                name: "PagamentosFatura");
        }
    }
}
