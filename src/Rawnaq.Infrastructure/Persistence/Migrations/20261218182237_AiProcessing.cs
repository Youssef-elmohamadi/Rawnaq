using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Rawnaq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiProcessing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    ProjectId = table.Column<long>(type: "bigint", nullable: true),
                    ActorId = table.Column<long>(type: "bigint", nullable: false),
                    Quote = table.Column<Guid>(type: "char(36)", nullable: true),
                    ChargePlan = table.Column<string>(type: "longtext", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Credits = table.Column<long>(type: "bigint", nullable: false),
                    SampleImageKey = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiJobs_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AiJobs_Projects_AccountId_ProjectId",
                        columns: x => new { x.AccountId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "AccountId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AiPrompts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    Service = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Template = table.Column<string>(type: "varchar(3000)", maxLength: 3000, nullable: false),
                    Active = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ActorId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiPrompts", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AiProviders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                        .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                    Version = table.Column<Guid>(type: "char(36)", nullable: false),
                    Settings = table.Column<string>(type: "longtext", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiProviders", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AiQueueGate",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiQueueGate", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AiWorkers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Version = table.Column<Guid>(type: "char(36)", nullable: false),
                    Active = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Images = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Text = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false),
                    SecretHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Models = table.Column<string>(type: "longtext", nullable: false),
                    ImageReady = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SeenUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiWorkers", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AiOperations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    JobId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    ProjectId = table.Column<long>(type: "bigint", nullable: true),
                    ProductId = table.Column<long>(type: "bigint", nullable: true),
                    ImageId = table.Column<long>(type: "bigint", nullable: true),
                    ProviderId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Model = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Service = table.Column<int>(type: "int", nullable: false),
                    PromptId = table.Column<long>(type: "bigint", nullable: true),
                    Snapshot = table.Column<string>(type: "longtext", nullable: false),
                    Facts = table.Column<string>(type: "longtext", nullable: true),
                    Language = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true),
                    ResultJson = table.Column<string>(type: "longtext", nullable: true),
                    ResultKey = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true),
                    ResultType = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    State = table.Column<int>(type: "int", nullable: false),
                    AvailableUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LeaseUntilUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LeaseId = table.Column<Guid>(type: "char(36)", nullable: true),
                    WorkerId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    Error = table.Column<int>(type: "int", nullable: false),
                    ImageWarning = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiOperations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiOperations_AiJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "AiJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AiOperations_AiPrompts_PromptId",
                        column: x => x.PromptId,
                        principalTable: "AiPrompts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AiOperations_AiProviders_ProviderId",
                        column: x => x.ProviderId,
                        principalTable: "AiProviders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AiAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    OperationId = table.Column<Guid>(type: "char(36)", nullable: false),
                    WorkerId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ClaimRequest = table.Column<Guid>(type: "char(36)", nullable: true),
                    ProviderId = table.Column<long>(type: "bigint", nullable: false),
                    ActorId = table.Column<long>(type: "bigint", nullable: false),
                    StartedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    InputTokens = table.Column<int>(type: "int", nullable: true),
                    OutputTokens = table.Column<int>(type: "int", nullable: true),
                    DurationMs = table.Column<int>(type: "int", nullable: true),
                    Images = table.Column<int>(type: "int", nullable: false),
                    Error = table.Column<int>(type: "int", nullable: false),
                    ProviderCost = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: true),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    CostKind = table.Column<int>(type: "int", nullable: false),
                    MerchantCredits = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiAttempts_AiOperations_OperationId",
                        column: x => x.OperationId,
                        principalTable: "AiOperations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_AiAttempts_ActorId_StartedUtc",
                table: "AiAttempts",
                columns: new[] { "ActorId", "StartedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AiAttempts_OperationId",
                table: "AiAttempts",
                column: "OperationId");

            migrationBuilder.CreateIndex(
                name: "IX_AiAttempts_ProviderId_StartedUtc",
                table: "AiAttempts",
                columns: new[] { "ProviderId", "StartedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AiAttempts_WorkerId_ClaimRequest",
                table: "AiAttempts",
                columns: new[] { "WorkerId", "ClaimRequest" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_AccountId_ProjectId_CreatedUtc",
                table: "AiJobs",
                columns: new[] { "AccountId", "ProjectId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_AccountId_Quote",
                table: "AiJobs",
                columns: new[] { "AccountId", "Quote" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_ActorId_CreatedUtc",
                table: "AiJobs",
                columns: new[] { "ActorId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AiOperations_JobId_State",
                table: "AiOperations",
                columns: new[] { "JobId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_AiOperations_PromptId",
                table: "AiOperations",
                column: "PromptId");

            migrationBuilder.CreateIndex(
                name: "IX_AiOperations_ProviderId",
                table: "AiOperations",
                column: "ProviderId");

            migrationBuilder.CreateIndex(
                name: "IX_AiOperations_State_AvailableUtc_Id",
                table: "AiOperations",
                columns: new[] { "State", "AvailableUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AiOperations_State_LeaseUntilUtc",
                table: "AiOperations",
                columns: new[] { "State", "LeaseUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AiOperations_WorkerId_State",
                table: "AiOperations",
                columns: new[] { "WorkerId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_AiPrompts_Service_Active",
                table: "AiPrompts",
                columns: new[] { "Service", "Active" });

            migrationBuilder.CreateIndex(
                name: "IX_AiPrompts_Service_Version",
                table: "AiPrompts",
                columns: new[] { "Service", "Version" },
                unique: true);

            migrationBuilder.CreateTable(
                name: "AiAssetNotices",
                columns: table => new
                {
                    JobId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Days = table.Column<int>(type: "int", nullable: false),
                    RecipientId = table.Column<long>(type: "bigint", nullable: false),
                    SentUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiAssetNotices", row => new { row.JobId, row.Days });
                    table.ForeignKey("FK_AiAssetNotices_AiJobs_JobId", row => row.JobId, "AiJobs", "Id", onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.Sql("INSERT INTO AiQueueGate (Id) VALUES (1);");
            migrationBuilder.Sql("""
                INSERT INTO ServicePrices (Service, Version, ArabicName, EnglishName, Unit, Active, Trial, EffectiveUtc)
                VALUES (16, 1, 'استخراج خصائص المنتج', 'Product attribute extraction', 1, 0, 0, '2000-01-01');
                """);
            migrationBuilder.Sql("""
                INSERT INTO AiPrompts (Service, Version, Template, Active, ActorId, CreatedUtc) VALUES
                (8, 1, 'Select a concise title from {{ProductName}} and {{Brand}}.', 1, 0, UTC_TIMESTAMP()),
                (9, 1, 'Select concise facts from {{OriginalDescription}} for {{TargetAudience}}.', 1, 0, UTC_TIMESTAMP()),
                (10, 1, 'Organize verified details from {{OriginalDescription}} and {{Attributes}}.', 1, 0, UTC_TIMESTAMP()),
                (11, 1, 'Select a factual SEO title from {{ProductName}} and {{Category}}.', 1, 0, UTC_TIMESTAMP()),
                (12, 1, 'Select a factual SEO description from {{OriginalDescription}}.', 1, 0, UTC_TIMESTAMP()),
                (13, 1, 'Select exact search terms from {{Category}} and {{ProductName}}.', 1, 0, UTC_TIMESTAMP()),
                (14, 1, 'Translate {{OriginalDescription}} literally into {{Language}}.', 1, 0, UTC_TIMESTAMP()),
                (15, 1, 'Produce a faithful product draft for {{Language}}.', 1, 0, UTC_TIMESTAMP()),
                (16, 1, 'Extract explicit facts from {{Attributes}} and {{OriginalDescription}}.', 1, 0, UTC_TIMESTAMP());
                """);
            migrationBuilder.Sql("""
                INSERT INTO PlatformPermissions (Code)
                SELECT ai.Code FROM (SELECT 'Platform.AI.Read' AS Code UNION ALL SELECT 'Platform.AI.Manage') ai
                WHERE NOT EXISTS (SELECT 1 FROM PlatformPermissions existing WHERE existing.Code = ai.Code);
                """);
            migrationBuilder.Sql("""
                INSERT INTO PlatformRolePermissions (RoleId, Code)
                SELECT staffRole.Id, permission.Code FROM AspNetRoles staffRole CROSS JOIN PlatformPermissions permission
                WHERE ((staffRole.NormalizedName = 'SUPER ADMIN' AND permission.Code IN ('Platform.AI.Read', 'Platform.AI.Manage')) OR
                    (staffRole.NormalizedName = 'OPERATIONS' AND permission.Code = 'Platform.AI.Read'))
                    AND NOT EXISTS (SELECT 1 FROM PlatformRolePermissions grantRow
                        WHERE grantRow.RoleId = staffRole.Id AND grantRow.Code = permission.Code);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AiAssetNotices");

            migrationBuilder.DropTable(
                name: "AiAttempts");

            migrationBuilder.DropTable(
                name: "AiQueueGate");

            migrationBuilder.DropTable(
                name: "AiWorkers");

            migrationBuilder.DropTable(
                name: "AiOperations");

            migrationBuilder.DropTable(
                name: "AiJobs");

            migrationBuilder.DropTable(
                name: "AiPrompts");

            migrationBuilder.DropTable(
                name: "AiProviders");
        }
    }
}
