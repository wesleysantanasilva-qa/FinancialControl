using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReceitasFixas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Recorrencias_DiaDoMes",
                table: "Recorrencias");

            migrationBuilder.AlterColumn<int>(
                name: "DiaDoMes",
                table: "Recorrencias",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            // Recorrências existentes ficam com "Mesmo mês" (1) e "Dia fixo" (1).
            migrationBuilder.AddColumn<int>(
                name: "ReferenciaDaReceita",
                table: "Recorrencias",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "RegraDoDia",
                table: "Recorrencias",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "AjustadaManualmente",
                table: "Receitas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MesOcorrencia",
                table: "Receitas",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecorrenciaId",
                table: "Receitas",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Recorrencias_DiaDoMes",
                table: "Recorrencias",
                sql: "(\"RegraDoDia\" = 1 AND \"DiaDoMes\" IS NOT NULL AND \"DiaDoMes\" BETWEEN 1 AND 31) OR (\"RegraDoDia\" = 2 AND \"DiaDoMes\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Recorrencias_ReferenciaDaReceita",
                table: "Recorrencias",
                sql: "\"ReferenciaDaReceita\" = 1 OR (\"ReferenciaDaReceita\" = 2 AND \"Tipo\" = 3)");

            migrationBuilder.CreateIndex(
                name: "IX_Receitas_RecorrenciaId_MesOcorrencia",
                table: "Receitas",
                columns: new[] { "RecorrenciaId", "MesOcorrencia" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Receitas_Recorrencias_RecorrenciaId",
                table: "Receitas",
                column: "RecorrenciaId",
                principalTable: "Recorrencias",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Receitas_Recorrencias_RecorrenciaId",
                table: "Receitas");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Recorrencias_DiaDoMes",
                table: "Recorrencias");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Recorrencias_ReferenciaDaReceita",
                table: "Recorrencias");

            migrationBuilder.DropIndex(
                name: "IX_Receitas_RecorrenciaId_MesOcorrencia",
                table: "Receitas");

            migrationBuilder.DropColumn(
                name: "ReferenciaDaReceita",
                table: "Recorrencias");

            migrationBuilder.DropColumn(
                name: "RegraDoDia",
                table: "Recorrencias");

            migrationBuilder.DropColumn(
                name: "AjustadaManualmente",
                table: "Receitas");

            migrationBuilder.DropColumn(
                name: "MesOcorrencia",
                table: "Receitas");

            migrationBuilder.DropColumn(
                name: "RecorrenciaId",
                table: "Receitas");

            // A versão anterior não conhece "Último dia útil": essas recorrências voltam como dia 31 (o último dia do
            // mês, sem pular fim de semana). As ocorrências já geradas não mudam.
            migrationBuilder.Sql("UPDATE \"Recorrencias\" SET \"DiaDoMes\" = 31 WHERE \"DiaDoMes\" IS NULL;");

            migrationBuilder.AlterColumn<int>(
                name: "DiaDoMes",
                table: "Recorrencias",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Recorrencias_DiaDoMes",
                table: "Recorrencias",
                sql: "\"DiaDoMes\" BETWEEN 1 AND 31");
        }
    }
}
