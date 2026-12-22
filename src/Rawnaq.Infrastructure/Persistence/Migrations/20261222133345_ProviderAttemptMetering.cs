using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProviderAttemptMetering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "EstimatedCost",
                table: "AiAttempts",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Model",
                table: "AiAttempts",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReservedTokens",
                table: "AiAttempts",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EstimatedCost",
                table: "AiAttempts");

            migrationBuilder.DropColumn(
                name: "Model",
                table: "AiAttempts");

            migrationBuilder.DropColumn(
                name: "ReservedTokens",
                table: "AiAttempts");
        }
    }
}
