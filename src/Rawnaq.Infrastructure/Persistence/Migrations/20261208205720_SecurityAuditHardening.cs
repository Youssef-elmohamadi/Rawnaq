using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SecurityAuditHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IdentityAttemptWindows",
                columns: table => new
                {
                    Digest = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    ExpiresAtUtc = table.Column<System.DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_IdentityAttemptWindows", row => row.Digest))
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_IdentityAttemptWindows_ExpiresAtUtc",
                table: "IdentityAttemptWindows",
                column: "ExpiresAtUtc");

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "MerchantMemberships",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "EntityType",
                table: "AuditLog",
                type: "varchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "User");

            migrationBuilder.AddColumn<int>(
                name: "FailedVerifications",
                table: "AccountSessions",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_MerchantMembership_Status",
                table: "MerchantMemberships",
                sql: "Status IN (1, 2, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_EntityType_TargetId_AtUtc",
                table: "AuditLog",
                columns: new[] { "EntityType", "TargetId", "AtUtc" });

            migrationBuilder.Sql("""
                UPDATE MerchantMemberships m
                SET Status = CASE
                    WHEN m.IsActive = 1 THEN 1
                    WHEN (
                        SELECT a.Action
                        FROM MerchantTeamAudit a
                        WHERE a.AccountId = m.AccountId
                          AND a.TargetId = m.UserId
                          AND a.Action IN ('Left', 'Removed', 'Accepted')
                        ORDER BY a.AtUtc DESC, a.Id DESC
                        LIMIT 1
                    ) = 'Left' THEN 2
                    ELSE 3
                END;
                """);

            migrationBuilder.Sql("""
                UPDATE AuditLog
                SET EntityType = 'Account'
                WHERE Action IN ('TenantRenamed', 'TenantLeft', 'TenantDeletionRequested', 'TenantDeletionCancelled');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "IdentityAttemptWindows");
            migrationBuilder.DropCheckConstraint(
                name: "CK_MerchantMembership_Status",
                table: "MerchantMemberships");

            migrationBuilder.DropIndex(
                name: "IX_AuditLog_EntityType_TargetId_AtUtc",
                table: "AuditLog");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "MerchantMemberships");

            migrationBuilder.DropColumn(
                name: "EntityType",
                table: "AuditLog");

            migrationBuilder.DropColumn(
                name: "FailedVerifications",
                table: "AccountSessions");
        }
    }
}
