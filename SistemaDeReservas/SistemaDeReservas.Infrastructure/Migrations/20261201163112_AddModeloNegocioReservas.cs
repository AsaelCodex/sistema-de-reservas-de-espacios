using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SistemaDeReservas.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddModeloNegocioReservas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EspacioId",
                table: "Reservas",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TiposEspacio",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nombre = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TiposEspacio", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Ubicaciones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nombre = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Ubicaciones", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Espacios",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nombre = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TipoEspacioId = table.Column<int>(type: "int", nullable: false),
                    UbicacionId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Espacios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Espacios_TiposEspacio_TipoEspacioId",
                        column: x => x.TipoEspacioId,
                        principalTable: "TiposEspacio",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Espacios_Ubicaciones_UbicacionId",
                        column: x => x.UbicacionId,
                        principalTable: "Ubicaciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "TiposEspacio",
                columns: new[] { "Id", "Nombre" },
                values: new object[] { 1, "Sin especificar" });

            migrationBuilder.InsertData(
                table: "Ubicaciones",
                columns: new[] { "Id", "Nombre" },
                values: new object[] { 1, "Sin especificar" });

            // RF-NEG-01: conservar el texto y resolver su identidad con la misma
            // expresión e intercalación que usa la disponibilidad histórica.
            migrationBuilder.Sql("""
                INSERT INTO [Espacios] ([Nombre], [TipoEspacioId], [UbicacionId])
                SELECT DISTINCT TRIM(UPPER([Espacio])), 1, 1
                FROM [Reservas];

                EXEC(N'UPDATE r SET [EspacioId] = e.[Id]
                    FROM [Reservas] AS r
                    JOIN [Espacios] AS e ON e.[Nombre] = TRIM(UPPER(r.[Espacio]));');
                """);

            migrationBuilder.AlterColumn<int>(
                name: "EspacioId",
                table: "Reservas",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reservas_EspacioId",
                table: "Reservas",
                column: "EspacioId");

            migrationBuilder.CreateIndex(
                name: "IX_Espacios_Nombre",
                table: "Espacios",
                column: "Nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Espacios_TipoEspacioId",
                table: "Espacios",
                column: "TipoEspacioId");

            migrationBuilder.CreateIndex(
                name: "IX_Espacios_UbicacionId",
                table: "Espacios",
                column: "UbicacionId");

            migrationBuilder.CreateIndex(
                name: "IX_TiposEspacio_Nombre",
                table: "TiposEspacio",
                column: "Nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Ubicaciones_Nombre",
                table: "Ubicaciones",
                column: "Nombre",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Reservas_Espacios_EspacioId",
                table: "Reservas",
                column: "EspacioId",
                principalTable: "Espacios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Reservas_Espacios_EspacioId",
                table: "Reservas");

            migrationBuilder.DropTable(
                name: "Espacios");

            migrationBuilder.DropTable(
                name: "TiposEspacio");

            migrationBuilder.DropTable(
                name: "Ubicaciones");

            migrationBuilder.DropIndex(
                name: "IX_Reservas_EspacioId",
                table: "Reservas");

            migrationBuilder.DropColumn(
                name: "EspacioId",
                table: "Reservas");
        }
    }
}
