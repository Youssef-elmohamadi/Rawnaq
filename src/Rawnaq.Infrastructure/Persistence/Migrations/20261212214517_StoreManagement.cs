using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StoreManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Stores",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    CreationKey = table.Column<Guid>(type: "char(36)", nullable: false),
                    Version = table.Column<Guid>(type: "char(36)", nullable: false),
                    Name = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false),
                    Website = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Platform = table.Column<int>(type: "int", nullable: true),
                    Category = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true),
                    Description = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    LogoKey = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    Archived = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Profile_Audience = table.Column<string>(type: "varchar(400)", maxLength: 400, nullable: true),
                    Profile_Instructions = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    Profile_Language = table.Column<int>(type: "int", nullable: true),
                    Profile_PrimaryColor = table.Column<string>(type: "varchar(7)", maxLength: 7, nullable: true),
                    Profile_SecondaryColor = table.Column<string>(type: "varchar(7)", maxLength: 7, nullable: true),
                    Profile_Tone = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Stores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Stores_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Stores_AccountId_Archived_UpdatedAtUtc_Id",
                table: "Stores",
                columns: new[] { "AccountId", "Archived", "UpdatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Stores_AccountId_CreationKey",
                table: "Stores",
                columns: new[] { "AccountId", "CreationKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Stores_AccountId_Name_Id",
                table: "Stores",
                columns: new[] { "AccountId", "Name", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Stores");
        }
    }
}
