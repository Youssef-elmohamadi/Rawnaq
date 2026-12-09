using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MerchantTeamMemberships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TEMPORARY TABLE IF EXISTS RawnaqOwnerPreflight;
                CREATE TEMPORARY TABLE RawnaqOwnerPreflight (
                    Passed INT NOT NULL,
                    CONSTRAINT CK_Rawnaq_Unambiguous_Legacy_Owner CHECK (Passed = 1)
                );
                INSERT INTO RawnaqOwnerPreflight (Passed)
                SELECT CASE WHEN EXISTS (
                    SELECT account.Id FROM Accounts account
                    LEFT JOIN AspNetUsers merchant ON merchant.AccountId = account.Id AND merchant.Kind = 1
                    GROUP BY account.Id HAVING COUNT(merchant.Id) <> 1
                ) THEN 0 ELSE 1 END;
                DROP TEMPORARY TABLE RawnaqOwnerPreflight;
                """);
            migrationBuilder.CreateTable(
                name: "MerchantMemberships",
                columns: table => new
                {
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Role = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Purchase = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Consume = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    JoinedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchantMemberships", x => new { x.AccountId, x.UserId });
                    table.CheckConstraint("CK_MerchantMembership_Role", "Role BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_MerchantMemberships_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MerchantMemberships_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MerchantTeamAudit",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    ActorId = table.Column<long>(type: "bigint", nullable: false),
                    TargetId = table.Column<long>(type: "bigint", nullable: true),
                    InvitationId = table.Column<long>(type: "bigint", nullable: true),
                    Action = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchantTeamAudit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MerchantTeamAudit_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MerchantInvitations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    IssuerId = table.Column<long>(type: "bigint", nullable: false),
                    Address = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    NormalizedAddress = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    Role = table.Column<int>(type: "int", nullable: false),
                    Digest = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchantInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MerchantInvitations_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MerchantInvitations_MerchantMemberships_AccountId_IssuerId",
                        columns: x => new { x.AccountId, x.IssuerId },
                        principalTable: "MerchantMemberships",
                        principalColumns: new[] { "AccountId", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_MerchantInvitations_AccountId_IssuerId",
                table: "MerchantInvitations",
                columns: new[] { "AccountId", "IssuerId" });

            migrationBuilder.CreateIndex(
                name: "IX_MerchantInvitations_AccountId_NormalizedAddress",
                table: "MerchantInvitations",
                columns: new[] { "AccountId", "NormalizedAddress" });

            migrationBuilder.CreateIndex(
                name: "IX_MerchantInvitations_Digest",
                table: "MerchantInvitations",
                column: "Digest",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MerchantMemberships_UserId_IsActive",
                table: "MerchantMemberships",
                columns: new[] { "UserId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_MerchantTeamAudit_AccountId_AtUtc",
                table: "MerchantTeamAudit",
                columns: new[] { "AccountId", "AtUtc" });

            migrationBuilder.Sql("""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                SELECT merchant.AccountId, merchant.Id, 1, 1, 0, 0, 1, account.CreatedAtUtc
                FROM AspNetUsers merchant INNER JOIN Accounts account ON account.Id = merchant.AccountId
                WHERE merchant.Kind = 1;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TEMPORARY TABLE IF EXISTS RawnaqTeamRollbackPreflight;
                CREATE TEMPORARY TABLE RawnaqTeamRollbackPreflight (
                    Passed INT NOT NULL,
                    CONSTRAINT CK_Rawnaq_Team_History_Must_Be_Preserved CHECK (Passed = 1)
                );
                INSERT INTO RawnaqTeamRollbackPreflight (Passed)
                SELECT CASE WHEN EXISTS (SELECT 1 FROM MerchantInvitations)
                    OR EXISTS (SELECT 1 FROM MerchantTeamAudit)
                    OR EXISTS (
                        SELECT 1 FROM MerchantMemberships membership INNER JOIN AspNetUsers merchant ON merchant.Id=membership.UserId
                        WHERE membership.Role<>1 OR membership.IsActive<>1 OR membership.Version<>1
                            OR merchant.AccountId IS NULL OR merchant.AccountId<>membership.AccountId
                    ) THEN 0 ELSE 1 END;
                DROP TEMPORARY TABLE RawnaqTeamRollbackPreflight;
                """);
            migrationBuilder.DropTable(
                name: "MerchantInvitations");

            migrationBuilder.DropTable(
                name: "MerchantTeamAudit");

            migrationBuilder.DropTable(
                name: "MerchantMemberships");
        }
    }
}
