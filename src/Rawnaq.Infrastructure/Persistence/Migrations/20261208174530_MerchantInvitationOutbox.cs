using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MerchantInvitationOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MerchantInvitationDeliveries",
                columns: table => new
                {
                    InvitationId = table.Column<long>(type: "bigint", nullable: false),
                    Digest = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ProtectedLink = table.Column<string>(type: "longtext", nullable: false),
                    Locale = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    AvailableAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LeaseUntilUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LeaseId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchantInvitationDeliveries", x => x.InvitationId);
                    table.ForeignKey(
                        name: "FK_MerchantInvitationDeliveries_MerchantInvitations_InvitationId",
                        column: x => x.InvitationId,
                        principalTable: "MerchantInvitations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_MerchantInvitationDeliveries_AvailableAtUtc_LeaseUntilUtc",
                table: "MerchantInvitationDeliveries",
                columns: new[] { "AvailableAtUtc", "LeaseUntilUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TEMPORARY TABLE IF EXISTS RawnaqInvitationOutboxRollbackGuard;
                CREATE TEMPORARY TABLE RawnaqInvitationOutboxRollbackGuard (
                    Passed INT NOT NULL,
                    CONSTRAINT CK_Rawnaq_Rollback_Requires_Empty_Invitation_Outbox CHECK (Passed = 1)
                );
                INSERT INTO RawnaqInvitationOutboxRollbackGuard (Passed)
                SELECT CASE WHEN EXISTS (SELECT 1 FROM MerchantInvitationDeliveries) THEN 0 ELSE 1 END;
                DROP TEMPORARY TABLE RawnaqInvitationOutboxRollbackGuard;
                """);
            migrationBuilder.DropTable(
                name: "MerchantInvitationDeliveries");
        }
    }
}
