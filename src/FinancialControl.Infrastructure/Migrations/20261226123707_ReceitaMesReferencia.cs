using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReceitaMesReferencia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MesReferencia",
                table: "Receitas",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receitas_UsuarioId_MesReferencia",
                table: "Receitas",
                columns: new[] { "UsuarioId", "MesReferencia" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Receitas_UsuarioId_MesReferencia",
                table: "Receitas");

            migrationBuilder.DropColumn(
                name: "MesReferencia",
                table: "Receitas");
        }
    }
}
