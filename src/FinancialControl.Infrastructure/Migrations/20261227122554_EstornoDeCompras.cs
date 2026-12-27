using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EstornoDeCompras : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CreditoGerado",
                table: "Compras",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EstornadaEm",
                table: "Compras",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ParcelasRemovidas",
                table: "Compras",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CreditosEstorno",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UsuarioId = table.Column<string>(type: "text", nullable: false),
                    CompraId = table.Column<Guid>(type: "uuid", nullable: false),
                    DescricaoDaCompra = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CartaoId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoriaId = table.Column<Guid>(type: "uuid", nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    EstornadaEm = table.Column<DateOnly>(type: "date", nullable: false),
                    APartirDe = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditosEstorno", x => x.Id);
                    table.CheckConstraint("CK_CreditosEstorno_Valor", "\"Valor\" >= 0.01");
                    table.ForeignKey(
                        name: "FK_CreditosEstorno_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CreditosEstorno_Cartoes_CartaoId",
                        column: x => x.CartaoId,
                        principalTable: "Cartoes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CreditosEstorno_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CreditosEstorno_Compras_CompraId",
                        column: x => x.CompraId,
                        principalTable: "Compras",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CreditosEstorno_CartaoId",
                table: "CreditosEstorno",
                column: "CartaoId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditosEstorno_CategoriaId",
                table: "CreditosEstorno",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditosEstorno_CompraId",
                table: "CreditosEstorno",
                column: "CompraId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditosEstorno_UsuarioId_CartaoId",
                table: "CreditosEstorno",
                columns: new[] { "UsuarioId", "CartaoId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CreditosEstorno");

            migrationBuilder.DropColumn(
                name: "CreditoGerado",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "EstornadaEm",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "ParcelasRemovidas",
                table: "Compras");
        }
    }
}
