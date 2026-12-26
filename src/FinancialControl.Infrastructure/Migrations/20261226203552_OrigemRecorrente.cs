using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrigemRecorrente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "VeioDeRecorrencia",
                table: "Despesas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "VeioDeRecorrencia",
                table: "Compras",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Ocorrências ainda vinculadas vieram de recorrência. As já desvinculadas por uma exclusão anterior
            // perderam o vínculo e não há como recuperá-lo: ficam como avulsas (limitação da migração).
            migrationBuilder.Sql("UPDATE \"Despesas\" SET \"VeioDeRecorrencia\" = TRUE WHERE \"RecorrenciaId\" IS NOT NULL;");
            migrationBuilder.Sql("UPDATE \"Compras\" SET \"VeioDeRecorrencia\" = TRUE WHERE \"RecorrenciaId\" IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VeioDeRecorrencia",
                table: "Despesas");

            migrationBuilder.DropColumn(
                name: "VeioDeRecorrencia",
                table: "Compras");
        }
    }
}
