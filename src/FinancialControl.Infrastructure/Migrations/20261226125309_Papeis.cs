using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace FinancialControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Papeis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "AspNetRoles",
                columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
                values: new object[,]
                {
                    { "6c1f0a52-0000-4a3e-9d0b-00000000a001", "6c1f0a52-0000-4a3e-9d0b-00000000a001", "Admin", "ADMIN" },
                    { "6c1f0a52-0000-4a3e-9d0b-00000000a002", "6c1f0a52-0000-4a3e-9d0b-00000000a002", "Usuario", "USUARIO" }
                });

            // Quem já existia (cadastrado antes dos papéis) vira usuário comum.
            // O primeiro admin é promovido na inicialização, por Admin:Email.
            migrationBuilder.Sql("""
                INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
                SELECT u."Id", '6c1f0a52-0000-4a3e-9d0b-00000000a002'
                FROM "AspNetUsers" u
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUserRoles" r WHERE r."UserId" = u."Id");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: "6c1f0a52-0000-4a3e-9d0b-00000000a001");

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: "6c1f0a52-0000-4a3e-9d0b-00000000a002");
        }
    }
}
