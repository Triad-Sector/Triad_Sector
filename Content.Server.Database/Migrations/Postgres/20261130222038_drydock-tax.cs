using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Server.Database.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class drydocktax : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "blueprint_value",
                table: "drydock_revision",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "tax_value",
                table: "drydock_revision",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "blueprint_value",
                table: "drydock_revision");

            migrationBuilder.DropColumn(
                name: "tax_value",
                table: "drydock_revision");
        }
    }
}
