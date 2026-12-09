using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MerchantTenantMembershipCutover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TEMPORARY TABLE IF EXISTS RawnaqCutoverGuard;
                CREATE TEMPORARY TABLE RawnaqCutoverGuard (
                    Passed INT NOT NULL,
                    CONSTRAINT CK_Rawnaq_Cutover_Preserves_Ownership CHECK (Passed = 1)
                );
                INSERT INTO RawnaqCutoverGuard (Passed)
                SELECT CASE WHEN EXISTS (
                    SELECT a.Id FROM Accounts a
                    LEFT JOIN MerchantMemberships m ON m.AccountId=a.Id AND m.Role=1 AND m.IsActive=1
                    GROUP BY a.Id HAVING COUNT(m.UserId)<>1
                ) OR EXISTS (
                    SELECT 1 FROM AspNetUsers u WHERE u.Kind=1 AND NOT EXISTS (
                        SELECT 1 FROM MerchantMemberships m WHERE m.AccountId=u.AccountId AND m.UserId=u.Id
                    )
                ) OR EXISTS (
                    SELECT 1 FROM MerchantMemberships m JOIN AspNetUsers u ON u.Id=m.UserId WHERE u.Kind<>1
                ) THEN 0 ELSE 1 END;
                DROP TEMPORARY TABLE RawnaqCutoverGuard;
                """);
            var dropCheck = ActiveProvider == "MySql.EntityFrameworkCore" ? "DROP CHECK" : "DROP CONSTRAINT";
            migrationBuilder.Sql($"""
                ALTER TABLE AspNetUsers
                    DROP FOREIGN KEY FK_AspNetUsers_Accounts_AccountId,
                    DROP INDEX IX_AspNetUsers_AccountId,
                    {dropCheck} CK_AspNetUsers_AccountKind,
                    DROP COLUMN AccountId,
                    ADD CONSTRAINT CK_AspNetUsers_Kind CHECK (Kind IN (1, 2));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TEMPORARY TABLE IF EXISTS RawnaqCutoverRollbackGuard;
                CREATE TEMPORARY TABLE RawnaqCutoverRollbackGuard (
                    Passed INT NOT NULL,
                    CONSTRAINT CK_Rawnaq_Rollback_Requires_One_Membership CHECK (Passed = 1)
                );
                INSERT INTO RawnaqCutoverRollbackGuard (Passed)
                SELECT CASE WHEN EXISTS (
                    SELECT u.Id FROM AspNetUsers u LEFT JOIN MerchantMemberships m ON m.UserId=u.Id
                    WHERE u.Kind=1 GROUP BY u.Id HAVING COUNT(m.AccountId)<>1
                ) THEN 0 ELSE 1 END;
                DROP TEMPORARY TABLE RawnaqCutoverRollbackGuard;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_Kind",
                table: "AspNetUsers");

            migrationBuilder.AddColumn<long>(
                name: "AccountId",
                table: "AspNetUsers",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE AspNetUsers u JOIN MerchantMemberships m ON m.UserId=u.Id
                SET u.AccountId=m.AccountId WHERE u.Kind=1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_AccountId",
                table: "AspNetUsers",
                column: "AccountId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_AccountKind",
                table: "AspNetUsers",
                sql: "(Kind = 1 AND AccountId IS NOT NULL) OR (Kind = 2 AND AccountId IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_Accounts_AccountId",
                table: "AspNetUsers",
                column: "AccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
