using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RolesPermissionsAndAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformSessionVerifications",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformSessionVerifications", x => x.SessionId);
                    table.ForeignKey("FK_PlatformSessionVerifications_AccountSessions_SessionId",
                        x => x.SessionId, "AccountSessions", "Id", onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AuditLog",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    AtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ActorId = table.Column<long>(type: "bigint", nullable: true),
                    TargetId = table.Column<long>(type: "bigint", nullable: false),
                    Action = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Before = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true),
                    After = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true),
                    Reason = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    CorrelationId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLog", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlatformAccessGuards",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Initialized = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformAccessGuards", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlatformPermissions",
                columns: table => new
                {
                    Code = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformPermissions", x => x.Code);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlatformRolePermissions",
                columns: table => new
                {
                    RoleId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "varchar(100)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformRolePermissions", x => new { x.RoleId, x.Code });
                    table.ForeignKey(
                        name: "FK_PlatformRolePermissions_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlatformRolePermissions_PlatformPermissions_Code",
                        column: x => x.Code,
                        principalTable: "PlatformPermissions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlatformUserPermissions",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "varchar(100)", nullable: false),
                    Allowed = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformUserPermissions", x => new { x.UserId, x.Code });
                    table.ForeignKey(
                        name: "FK_PlatformUserPermissions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlatformUserPermissions_PlatformPermissions_Code",
                        column: x => x.Code,
                        principalTable: "PlatformPermissions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_ActorId_AtUtc",
                table: "AuditLog",
                columns: new[] { "ActorId", "AtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_AtUtc_Id",
                table: "AuditLog",
                columns: new[] { "AtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_TargetId_AtUtc",
                table: "AuditLog",
                columns: new[] { "TargetId", "AtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformRolePermissions_Code",
                table: "PlatformRolePermissions",
                column: "Code");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformUserPermissions_Code",
                table: "PlatformUserPermissions",
                column: "Code");

            migrationBuilder.InsertData("PlatformAccessGuards", new[] { "Id", "Initialized" }, new object[] { 1, false });
            migrationBuilder.Sql("""
                INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
                SELECT 'Super Admin', 'SUPER ADMIN', 'Rawnaq:RolesPermissionsAndAudit'
                WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'SUPER ADMIN');
                INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
                SELECT 'Finance', 'FINANCE', 'Rawnaq:RolesPermissionsAndAudit'
                WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'FINANCE');
                INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
                SELECT 'Support', 'SUPPORT', 'Rawnaq:RolesPermissionsAndAudit'
                WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'SUPPORT');
                INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
                SELECT 'Content Manager', 'CONTENT MANAGER', 'Rawnaq:RolesPermissionsAndAudit'
                WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'CONTENT MANAGER');
                INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
                SELECT 'Operations', 'OPERATIONS', 'Rawnaq:RolesPermissionsAndAudit'
                WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'OPERATIONS');
                INSERT INTO PlatformPermissions (Code) VALUES
                ('Platform.Home'),
                ('Platform.Staff.Manage'),
                ('Platform.Audit.Read'),
                ('Platform.Credits.Adjust'),
                ('Platform.Settings.Manage'),
                ('Platform.Payments.Evidence.Read'),
                ('Platform.Payments.Approve'),
                ('Platform.Credits.Read'),
                ('Platform.Packages.Read'),
                ('Platform.Packages.Write'),
                ('Platform.Coupons.Read'),
                ('Platform.Coupons.Write'),
                ('Platform.Finance.Reports.Read'),
                ('Platform.Finance.Reports.Export'),
                ('Platform.Support.Assigned.Read'),
                ('Platform.Support.Assigned.Write'),
                ('Platform.Support.CaseAsset.Read'),
                ('Platform.Content.Read'),
                ('Platform.Content.Write'),
                ('Platform.Content.Publish'),
                ('Platform.Jobs.Read'),
                ('Platform.Jobs.Retry'),
                ('Platform.Providers.Health.Read');
                INSERT INTO PlatformRolePermissions (RoleId, Code)
                SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
                WHERE platformRole.NormalizedName = 'SUPER ADMIN';
                INSERT INTO PlatformRolePermissions (RoleId, Code)
                SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
                WHERE platformRole.NormalizedName = 'FINANCE'
                  AND permission.Code IN ('Platform.Home', 'Platform.Payments.Evidence.Read', 'Platform.Payments.Approve', 'Platform.Credits.Read', 'Platform.Packages.Read', 'Platform.Packages.Write', 'Platform.Coupons.Read', 'Platform.Coupons.Write', 'Platform.Finance.Reports.Read', 'Platform.Finance.Reports.Export');
                INSERT INTO PlatformRolePermissions (RoleId, Code)
                SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
                WHERE platformRole.NormalizedName = 'SUPPORT'
                  AND permission.Code IN ('Platform.Home', 'Platform.Support.Assigned.Read', 'Platform.Support.Assigned.Write', 'Platform.Support.CaseAsset.Read');
                INSERT INTO PlatformRolePermissions (RoleId, Code)
                SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
                WHERE platformRole.NormalizedName = 'CONTENT MANAGER'
                  AND permission.Code IN ('Platform.Home', 'Platform.Content.Read', 'Platform.Content.Write', 'Platform.Content.Publish');
                INSERT INTO PlatformRolePermissions (RoleId, Code)
                SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
                WHERE platformRole.NormalizedName = 'OPERATIONS'
                  AND permission.Code IN ('Platform.Home', 'Platform.Jobs.Read', 'Platform.Jobs.Retry', 'Platform.Providers.Health.Read');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditLog");

            migrationBuilder.DropTable(
                name: "PlatformAccessGuards");

            migrationBuilder.DropTable(
                name: "PlatformRolePermissions");

            migrationBuilder.DropTable(
                name: "PlatformUserPermissions");

            migrationBuilder.DropTable(
                name: "PlatformPermissions");

            migrationBuilder.Sql("""
                DELETE seeded FROM AspNetRoles seeded
                LEFT JOIN AspNetUserRoles membership ON membership.RoleId = seeded.Id
                LEFT JOIN AspNetRoleClaims claim ON claim.RoleId = seeded.Id
                WHERE seeded.ConcurrencyStamp = 'Rawnaq:RolesPermissionsAndAudit' AND membership.RoleId IS NULL AND claim.RoleId IS NULL;
                """);

            migrationBuilder.DropTable(name: "PlatformSessionVerifications");
        }
    }
}
