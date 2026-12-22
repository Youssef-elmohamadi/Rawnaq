using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WalletAndPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CreditPackages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    Version = table.Column<Guid>(type: "char(36)", nullable: false),
                    Active = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Featured = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    StartsUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    EndsUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Credits = table.Column<long>(type: "bigint", nullable: false),
                    Bonus = table.Column<long>(type: "bigint", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    Settings = table.Column<string>(type: "longtext", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditPackages", x => x.Id);
                    table.CheckConstraint("CK_CreditPackages_Values", "Credits > 0 AND Bonus >= 0 AND Price > 0");
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "CreditQuotes",
                columns: table => new
                {
                    Reference = table.Column<Guid>(type: "char(36)", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false),
                    MerchantId = table.Column<long>(type: "bigint", nullable: false),
                    ProjectVersion = table.Column<Guid>(type: "char(36)", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    AcceptedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Snapshot = table.Column<string>(type: "longtext", nullable: false),
                    Required = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditQuotes", x => x.Reference);
                    table.UniqueConstraint("AK_CreditQuotes_AccountId_Reference", x => new { x.AccountId, x.Reference });
                    table.CheckConstraint("CK_CreditQuotes_Required", "Required >= 0");
                    table.ForeignKey(
                        name: "FK_CreditQuotes_AspNetUsers_MerchantId",
                        column: x => x.MerchantId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditQuotes_Projects_AccountId_ProjectId",
                        columns: x => new { x.AccountId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "AccountId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "CreditWallets",
                columns: table => new
                {
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Available = table.Column<long>(type: "bigint", nullable: false),
                    Reserved = table.Column<long>(type: "bigint", nullable: false),
                    Purchased = table.Column<long>(type: "bigint", nullable: false),
                    Consumed = table.Column<long>(type: "bigint", nullable: false),
                    Promotional = table.Column<long>(type: "bigint", nullable: false),
                    Refunded = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditWallets", x => x.AccountId);
                    table.CheckConstraint("CK_CreditWallets_Balances", "Available >= 0 AND Reserved >= 0 AND Purchased >= 0 AND Consumed >= 0 AND Promotional >= 0 AND Refunded >= 0");
                    table.ForeignKey(
                        name: "FK_CreditWallets_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PaymentChannels",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    Version = table.Column<Guid>(type: "char(36)", nullable: false),
                    Active = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Settings = table.Column<string>(type: "longtext", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentChannels", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ServicePrices",
                columns: table => new
                {
                    Service = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ArabicName = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false),
                    EnglishName = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false),
                    Unit = table.Column<int>(type: "int", nullable: false),
                    Credits = table.Column<long>(type: "bigint", nullable: true),
                    ProviderCost = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    Active = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Trial = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    EffectiveUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServicePrices", x => new { x.Service, x.Version });
                    table.CheckConstraint("CK_ServicePrices_Cost", "(Credits IS NULL OR Credits >= 0) AND (ProviderCost IS NULL OR ProviderCost >= 0) AND (Active = 0 OR Credits IS NOT NULL)");
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "CreditReservations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Quote = table.Column<Guid>(type: "char(36)", nullable: false),
                    Operation = table.Column<Guid>(type: "char(36)", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    SettledCredits = table.Column<long>(type: "bigint", nullable: false),
                    SettlementDigest = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditReservations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CreditReservations_CreditQuotes_AccountId_Quote",
                        columns: x => new { x.AccountId, x.Quote },
                        principalTable: "CreditQuotes",
                        principalColumns: new[] { "AccountId", "Reference" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "CreditLedger",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    Reference = table.Column<Guid>(type: "char(36)", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<long>(type: "bigint", nullable: false),
                    Before = table.Column<long>(type: "bigint", nullable: false),
                    After = table.Column<long>(type: "bigint", nullable: false),
                    ReservedBefore = table.Column<long>(type: "bigint", nullable: false),
                    ReservedAfter = table.Column<long>(type: "bigint", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: true),
                    Operation = table.Column<Guid>(type: "char(36)", nullable: true),
                    ActorId = table.Column<long>(type: "bigint", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Reason = table.Column<string>(type: "varchar(400)", maxLength: 400, nullable: false),
                    RequestKey = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditLedger", x => x.Id);
                    table.CheckConstraint("CK_CreditLedger_Balances", "`Before` >= 0 AND `After` >= 0 AND ReservedBefore >= 0 AND ReservedAfter >= 0");
                    table.ForeignKey(
                        name: "FK_CreditLedger_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditLedger_CreditWallets_AccountId",
                        column: x => x.AccountId,
                        principalTable: "CreditWallets",
                        principalColumn: "AccountId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditLedger_Projects_AccountId_ProjectId",
                        columns: x => new { x.AccountId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "AccountId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "CreditPurchases",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    MerchantId = table.Column<long>(type: "bigint", nullable: false),
                    PackageId = table.Column<long>(type: "bigint", nullable: false),
                    ChannelId = table.Column<long>(type: "bigint", nullable: false),
                    Reference = table.Column<Guid>(type: "char(36)", nullable: false),
                    PackageSnapshot = table.Column<string>(type: "longtext", nullable: false),
                    ChannelSnapshot = table.Column<string>(type: "longtext", nullable: false),
                    AmountDue = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    CreditUnits = table.Column<long>(type: "bigint", nullable: false),
                    PaymentReference = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    NormalizedReference = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    ApprovedReference = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ReceiptKey = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true),
                    ReceiptType = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DecidedBy = table.Column<long>(type: "bigint", nullable: true),
                    DecidedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Reason = table.Column<string>(type: "varchar(400)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditPurchases", x => x.Id);
                    table.CheckConstraint("CK_CreditPurchases_Values", "CreditUnits > 0 AND AmountDue > 0");
                    table.ForeignKey(
                        name: "FK_CreditPurchases_AspNetUsers_DecidedBy",
                        column: x => x.DecidedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditPurchases_AspNetUsers_MerchantId",
                        column: x => x.MerchantId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditPurchases_CreditPackages_PackageId",
                        column: x => x.PackageId,
                        principalTable: "CreditPackages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditPurchases_CreditWallets_AccountId",
                        column: x => x.AccountId,
                        principalTable: "CreditWallets",
                        principalColumn: "AccountId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditPurchases_PaymentChannels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "PaymentChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "CreditTrialUses",
                columns: table => new
                {
                    MerchantId = table.Column<long>(type: "bigint", nullable: false),
                    ProductId = table.Column<long>(type: "bigint", nullable: false),
                    ImageKey = table.Column<long>(type: "bigint", nullable: false),
                    ReservationId = table.Column<long>(type: "bigint", nullable: false),
                    Used = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditTrialUses", x => new { x.MerchantId, x.ProductId, x.ImageKey });
                    table.ForeignKey(
                        name: "FK_CreditTrialUses_AspNetUsers_MerchantId",
                        column: x => x.MerchantId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditTrialUses_CreditReservations_ReservationId",
                        column: x => x.ReservationId,
                        principalTable: "CreditReservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_CreditLedger_AccountId_AtUtc_Id",
                table: "CreditLedger",
                columns: new[] { "AccountId", "AtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditLedger_AccountId_ProjectId_Kind",
                table: "CreditLedger",
                columns: new[] { "AccountId", "ProjectId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditLedger_AccountId_RequestKey",
                table: "CreditLedger",
                columns: new[] { "AccountId", "RequestKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditLedger_ActorId",
                table: "CreditLedger",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditLedger_Reference",
                table: "CreditLedger",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditPackages_Active_Position_Id",
                table: "CreditPackages",
                columns: new[] { "Active", "Position", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_AccountId_CreatedUtc_Id",
                table: "CreditPurchases",
                columns: new[] { "AccountId", "CreatedUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_AccountId_Reference",
                table: "CreditPurchases",
                columns: new[] { "AccountId", "Reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_ChannelId_ApprovedReference",
                table: "CreditPurchases",
                columns: new[] { "ChannelId", "ApprovedReference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_DecidedBy",
                table: "CreditPurchases",
                column: "DecidedBy");

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_MerchantId",
                table: "CreditPurchases",
                column: "MerchantId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_PackageId",
                table: "CreditPurchases",
                column: "PackageId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_RequestReference",
                table: "CreditPurchases",
                columns: new[] { "AccountId", "ChannelId", "NormalizedReference", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditPurchases_Status_CreatedUtc_Id",
                table: "CreditPurchases",
                columns: new[] { "Status", "CreatedUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditQuotes_AccountId_ProjectId_ExpiresUtc",
                table: "CreditQuotes",
                columns: new[] { "AccountId", "ProjectId", "ExpiresUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditQuotes_MerchantId",
                table: "CreditQuotes",
                column: "MerchantId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditReservations_AccountId_Operation",
                table: "CreditReservations",
                columns: new[] { "AccountId", "Operation" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditReservations_AccountId_Quote",
                table: "CreditReservations",
                columns: new[] { "AccountId", "Quote" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditReservations_State_ExpiresUtc",
                table: "CreditReservations",
                columns: new[] { "State", "ExpiresUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditTrialUses_ReservationId",
                table: "CreditTrialUses",
                column: "ReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePrices_Service_EffectiveUtc_Version",
                table: "ServicePrices",
                columns: new[] { "Service", "EffectiveUtc", "Version" });

            migrationBuilder.Sql("""
                INSERT INTO CreditWallets (AccountId, Available, Reserved, Purchased, Consumed, Promotional, Refunded)
                SELECT Id, 0, 0, 0, 0, 0, 0 FROM Accounts;
                """);
            migrationBuilder.Sql("""
                INSERT INTO ServicePrices (Service, Version, ArabicName, EnglishName, Unit, Active, Trial, EffectiveUtc) VALUES
                    (1, 1, 'إزالة الخلفية', 'Background removal', 2, 0, 0, '2000-01-01'),
                    (2, 1, 'تحسين الصورة', 'Image enhancement', 2, 0, 0, '2000-01-01'),
                    (3, 1, 'تصحيح الإضاءة', 'Lighting correction', 2, 0, 0, '2000-01-01'),
                    (4, 1, 'توليد خلفية', 'Background generation', 2, 0, 0, '2000-01-01'),
                    (5, 1, 'تغيير مقاس الصورة', 'Image resizing', 2, 0, 0, '2000-01-01'),
                    (6, 1, 'إظهار أبعاد المنتج', 'Product dimension overlays', 2, 0, 0, '2000-01-01'),
                    (7, 1, 'نسخ إضافية للصور', 'Additional image variations', 3, 0, 0, '2000-01-01'),
                    (8, 1, 'توليد عنوان المنتج', 'Product title generation', 1, 0, 0, '2000-01-01'),
                    (9, 1, 'توليد وصف قصير', 'Short description generation', 1, 0, 0, '2000-01-01'),
                    (10, 1, 'توليد وصف تفصيلي', 'Long description generation', 1, 0, 0, '2000-01-01'),
                    (11, 1, 'توليد عنوان لمحركات البحث', 'SEO title generation', 1, 0, 0, '2000-01-01'),
                    (12, 1, 'توليد وصف لمحركات البحث', 'SEO description generation', 1, 0, 0, '2000-01-01'),
                    (13, 1, 'توليد الكلمات المفتاحية', 'Keyword generation', 1, 0, 0, '2000-01-01'),
                    (14, 1, 'الترجمة', 'Translation', 1, 0, 0, '2000-01-01'),
                    (15, 1, 'توليد محتوى ثنائي اللغة', 'Bilingual content generation', 1, 0, 0, '2000-01-01');
                """);
            migrationBuilder.Sql("""
                INSERT INTO PlatformPermissions (Code)
                SELECT Code FROM (
                    SELECT 'Platform.Pricing.Read' AS Code
                    UNION ALL SELECT 'Platform.Pricing.Write'
                    UNION ALL SELECT 'Platform.Payments.Channels.Write'
                ) AS billing
                WHERE NOT EXISTS (SELECT 1 FROM PlatformPermissions AS permission WHERE permission.Code = billing.Code);
                """);
            migrationBuilder.Sql("""
                INSERT INTO PlatformRolePermissions (RoleId, Code)
                SELECT staffRole.Id, permission.Code
                FROM AspNetRoles AS staffRole CROSS JOIN PlatformPermissions AS permission
                WHERE ((staffRole.NormalizedName = 'SUPER ADMIN' AND permission.Code IN
                    ('Platform.Pricing.Read', 'Platform.Pricing.Write', 'Platform.Payments.Channels.Write')) OR
                    (staffRole.NormalizedName = 'FINANCE' AND permission.Code = 'Platform.Pricing.Read'))
                    AND NOT EXISTS (SELECT 1 FROM PlatformRolePermissions AS grantRow
                        WHERE grantRow.RoleId = staffRole.Id AND grantRow.Code = permission.Code);
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER TR_CreditLedger_NoUpdate BEFORE UPDATE ON CreditLedger
                FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Credit ledger entries are immutable';
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER TR_CreditLedger_NoDelete BEFORE DELETE ON CreditLedger
                FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Credit ledger entries are immutable';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CreditLedger");

            migrationBuilder.DropTable(
                name: "CreditPurchases");

            migrationBuilder.DropTable(
                name: "CreditTrialUses");

            migrationBuilder.DropTable(
                name: "ServicePrices");

            migrationBuilder.DropTable(
                name: "CreditPackages");

            migrationBuilder.DropTable(
                name: "CreditWallets");

            migrationBuilder.DropTable(
                name: "PaymentChannels");

            migrationBuilder.DropTable(
                name: "CreditReservations");

            migrationBuilder.DropTable(
                name: "CreditQuotes");
        }
    }
}
