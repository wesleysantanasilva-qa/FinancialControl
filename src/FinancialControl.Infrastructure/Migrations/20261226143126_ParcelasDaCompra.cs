using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialControl.Infrastructure.Migrations
{
    /// <summary>
    /// US08: compra parcelada. Cria a tabela Parcelas e converte cada compra existente numa compra de 1 parcela,
    /// com o valor total e o vencimento já gravado, antes de remover a coluna VencimentoFatura de Compras.
    /// </summary>
    public partial class ParcelasDaCompra : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Parcelas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompraId = table.Column<Guid>(type: "uuid", nullable: false),
                    Numero = table.Column<int>(type: "integer", nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Vencimento = table.Column<DateOnly>(type: "date", nullable: false),
                    Travada = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Parcelas", x => x.Id);
                    table.CheckConstraint("CK_Parcelas_Numero", "\"Numero\" BETWEEN 1 AND 48");
                    table.CheckConstraint("CK_Parcelas_Valor", "\"Valor\" >= 0.01");
                    table.ForeignKey(
                        name: "FK_Parcelas_Compras_CompraId",
                        column: x => x.CompraId,
                        principalTable: "Compras",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Migração de dados: cada compra vira 1 parcela com o mesmo valor e o mesmo vencimento, sem recalcular.
            migrationBuilder.Sql("""
                INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
                SELECT gen_random_uuid(), "Id", 1, "Valor", "VencimentoFatura", FALSE
                FROM "Compras";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Compras_UsuarioId_VencimentoFatura",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "VencimentoFatura",
                table: "Compras");

            migrationBuilder.CreateIndex(
                name: "IX_Compras_UsuarioId",
                table: "Compras",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_Parcelas_CompraId_Numero",
                table: "Parcelas",
                columns: new[] { "CompraId", "Numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Parcelas_Vencimento",
                table: "Parcelas",
                column: "Vencimento");
        }

        /// <summary>
        /// Volta à fatura única: o vencimento da compra passa a ser o da 1ª parcela. O parcelamento se perde
        /// (a compra fica inteira na fatura da 1ª parcela).
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Compras_UsuarioId",
                table: "Compras");

            migrationBuilder.AddColumn<DateOnly>(
                name: "VencimentoFatura",
                table: "Compras",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.Sql("""
                UPDATE "Compras" AS c
                SET "VencimentoFatura" = p."Vencimento"
                FROM "Parcelas" AS p
                WHERE p."CompraId" = c."Id" AND p."Numero" = 1;
                """);

            migrationBuilder.DropTable(
                name: "Parcelas");

            migrationBuilder.CreateIndex(
                name: "IX_Compras_UsuarioId_VencimentoFatura",
                table: "Compras",
                columns: new[] { "UsuarioId", "VencimentoFatura" });
        }
    }
}
