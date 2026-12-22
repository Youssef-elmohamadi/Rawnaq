using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

namespace Rawnaq.Infrastructure.Persistence.Migrations;

public sealed partial class ProjectCatalogIntake : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint("AK_Stores_AccountId_Id", "Stores", new[] { "AccountId", "Id" });

        migrationBuilder.CreateTable(
            name: "Projects",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                    .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                StoreId = table.Column<long>(type: "bigint", nullable: false),
                CreatedBy = table.Column<long>(type: "bigint", nullable: false),
                CreationKey = table.Column<Guid>(type: "char(36)", nullable: false),
                Version = table.Column<Guid>(type: "char(36)", nullable: false),
                Name = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false),
                Description = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                Enhancements = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                ArchivedFrom = table.Column<int>(type: "int", nullable: true),
                Step = table.Column<int>(type: "int", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                ConfirmedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                Brand_Audience = table.Column<string>(type: "varchar(400)", maxLength: 400, nullable: true),
                Brand_Instructions = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                Brand_Language = table.Column<int>(type: "int", nullable: true),
                Brand_PrimaryColor = table.Column<string>(type: "varchar(7)", maxLength: 7, nullable: true),
                Brand_SecondaryColor = table.Column<string>(type: "varchar(7)", maxLength: 7, nullable: true),
                Brand_Tone = table.Column<int>(type: "int", nullable: true),
                Overrides_Audience = table.Column<string>(type: "varchar(400)", maxLength: 400, nullable: true),
                Overrides_Instructions = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                Overrides_Language = table.Column<int>(type: "int", nullable: true),
                Overrides_PrimaryColor = table.Column<string>(type: "varchar(7)", maxLength: 7, nullable: true),
                Overrides_SecondaryColor = table.Column<string>(type: "varchar(7)", maxLength: 7, nullable: true),
                Overrides_Tone = table.Column<int>(type: "int", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Projects", x => x.Id);
                table.UniqueConstraint("AK_Projects_AccountId_Id", x => new { x.AccountId, x.Id });
                table.ForeignKey("FK_Projects_Stores", x => new { x.AccountId, x.StoreId }, "Stores",
                    principalColumns: new[] { "AccountId", "Id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_Projects_Creator", x => x.CreatedBy, "AspNetUsers",
                    principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            })
            .Annotation("MySQL:Charset", "utf8mb4")
            .Annotation("MySql:CharSet", "utf8mb4");
        migrationBuilder.CreateIndex("UX_Projects_Creation", "Projects", new[] { "AccountId", "CreationKey" }, unique: true);
        migrationBuilder.CreateIndex("IX_Projects_Status", "Projects", new[] { "AccountId", "Status", "UpdatedAtUtc", "Id" });
        migrationBuilder.CreateIndex("IX_Projects_Store", "Projects", new[] { "AccountId", "StoreId", "Id" });
        migrationBuilder.CreateIndex("IX_Projects_Creator", "Projects", new[] { "CreatedBy" });

        migrationBuilder.CreateTable(
            name: "ProjectUploads",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                    .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                ProjectId = table.Column<long>(type: "bigint", nullable: false),
                Operation = table.Column<Guid>(type: "char(36)", nullable: false),
                Name = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                StorageKey = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                Kind = table.Column<int>(type: "int", nullable: false),
                State = table.Column<int>(type: "int", nullable: false),
                ExpiresAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                Bytes = table.Column<long>(type: "bigint", nullable: false),
                Digest = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                Sheet = table.Column<int>(type: "int", nullable: true),
                MappingVersion = table.Column<Guid>(type: "char(36)", nullable: true),
                MappingJson = table.Column<string>(type: "longtext", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectUploads", x => x.Id);
                table.UniqueConstraint("AK_ProjectUploads_AccountId_ProjectId_Id", x => new { x.AccountId, x.ProjectId, x.Id });
                table.ForeignKey("FK_ProjectUploads_Project", x => new { x.AccountId, x.ProjectId }, "Projects",
                    principalColumns: new[] { "AccountId", "Id" }, onDelete: ReferentialAction.Restrict);
            })
            .Annotation("MySQL:Charset", "utf8mb4")
            .Annotation("MySql:CharSet", "utf8mb4");
        migrationBuilder.CreateIndex("UX_ProjectUploads_Operation", "ProjectUploads", new[] { "AccountId", "ProjectId", "Operation" }, unique: true);
        migrationBuilder.CreateIndex("IX_ProjectUploads_Digest", "ProjectUploads", new[] { "AccountId", "ProjectId", "Digest" });
        migrationBuilder.CreateIndex("IX_ProjectUploads_Expiry", "ProjectUploads", new[] { "State", "ExpiresAtUtc" });

        migrationBuilder.CreateTable(
            name: "ProjectProducts",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                    .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                ProjectId = table.Column<long>(type: "bigint", nullable: false),
                UploadId = table.Column<long>(type: "bigint", nullable: true),
                MappingVersion = table.Column<Guid>(type: "char(36)", nullable: true),
                SourceRow = table.Column<long>(type: "bigint", nullable: true),
                OriginalJson = table.Column<string>(type: "longtext", nullable: true),
                ValuesJson = table.Column<string>(type: "longtext", nullable: false),
                Name = table.Column<string>(type: "varchar(240)", maxLength: 240, nullable: true),
                Sku = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: true),
                Category = table.Column<string>(type: "varchar(240)", maxLength: 240, nullable: true),
                Issues = table.Column<string>(type: "varchar(800)", maxLength: 800, nullable: true),
                Removed = table.Column<bool>(type: "tinyint(1)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectProducts", x => x.Id);
                table.UniqueConstraint("AK_ProjectProducts_AccountId_ProjectId_Id", x => new { x.AccountId, x.ProjectId, x.Id });
                table.ForeignKey("FK_ProjectProducts_Project", x => new { x.AccountId, x.ProjectId }, "Projects",
                    principalColumns: new[] { "AccountId", "Id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ProjectProducts_Upload", x => new { x.AccountId, x.ProjectId, x.UploadId }, "ProjectUploads",
                    principalColumns: new[] { "AccountId", "ProjectId", "Id" }, onDelete: ReferentialAction.Restrict);
            })
            .Annotation("MySQL:Charset", "utf8mb4")
            .Annotation("MySql:CharSet", "utf8mb4");
        migrationBuilder.CreateIndex("UX_ProjectProducts_Source", "ProjectProducts", new[] { "AccountId", "ProjectId", "UploadId", "MappingVersion", "SourceRow" }, unique: true);
        migrationBuilder.CreateIndex("IX_ProjectProducts_Sku", "ProjectProducts", new[] { "AccountId", "ProjectId", "Sku", "Id" });
        migrationBuilder.CreateIndex("IX_ProjectProducts_List", "ProjectProducts", new[] { "AccountId", "ProjectId", "Removed", "Id" });

        migrationBuilder.CreateTable(
            name: "ProjectImages",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn)
                    .Annotation("MySql:ValueGenerationStrategy", Microsoft.EntityFrameworkCore.Metadata.MySqlValueGenerationStrategy.IdentityColumn),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                ProjectId = table.Column<long>(type: "bigint", nullable: false),
                UploadId = table.Column<long>(type: "bigint", nullable: false),
                ProductId = table.Column<long>(type: "bigint", nullable: true),
                Name = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                StorageKey = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                MediaType = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                Digest = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                Order = table.Column<int>(type: "int", nullable: false),
                Match = table.Column<int>(type: "int", nullable: false),
                Removed = table.Column<bool>(type: "tinyint(1)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectImages", x => x.Id);
                table.ForeignKey("FK_ProjectImages_Upload", x => new { x.AccountId, x.ProjectId, x.UploadId }, "ProjectUploads",
                    principalColumns: new[] { "AccountId", "ProjectId", "Id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ProjectImages_Product", x => new { x.AccountId, x.ProjectId, x.ProductId }, "ProjectProducts",
                    principalColumns: new[] { "AccountId", "ProjectId", "Id" }, onDelete: ReferentialAction.Restrict);
            })
            .Annotation("MySQL:Charset", "utf8mb4")
            .Annotation("MySql:CharSet", "utf8mb4");
        migrationBuilder.CreateIndex("IX_ProjectImages_Upload", "ProjectImages", new[] { "AccountId", "ProjectId", "UploadId" });
        migrationBuilder.CreateIndex("IX_ProjectImages_Product", "ProjectImages", new[] { "AccountId", "ProjectId", "ProductId", "Order", "Id" });
        migrationBuilder.CreateIndex("IX_ProjectImages_Match", "ProjectImages", new[] { "AccountId", "ProjectId", "Removed", "Match", "Id" });
        migrationBuilder.CreateIndex("IX_ProjectImages_Digest", "ProjectImages", new[] { "AccountId", "ProjectId", "Digest" });

        migrationBuilder.CreateTable(
            name: "ProjectMatchKeys",
            columns: table => new
            {
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                ProjectId = table.Column<long>(type: "bigint", nullable: false),
                ProductId = table.Column<long>(type: "bigint", nullable: false),
                Digest = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectMatchKeys", x => new { x.AccountId, x.ProjectId, x.ProductId, x.Digest });
                table.ForeignKey("FK_ProjectMatchKeys_Product", x => new { x.AccountId, x.ProjectId, x.ProductId }, "ProjectProducts",
                    principalColumns: new[] { "AccountId", "ProjectId", "Id" }, onDelete: ReferentialAction.Restrict);
            })
            .Annotation("MySQL:Charset", "utf8mb4")
            .Annotation("MySql:CharSet", "utf8mb4");
        migrationBuilder.CreateIndex("IX_ProjectMatchKeys_Digest", "ProjectMatchKeys", new[] { "AccountId", "ProjectId", "Digest", "ProductId" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("ProjectMatchKeys");
        migrationBuilder.DropTable("ProjectImages");
        migrationBuilder.DropTable("ProjectProducts");
        migrationBuilder.DropTable("ProjectUploads");
        migrationBuilder.DropTable("Projects");
        migrationBuilder.DropUniqueConstraint("AK_Stores_AccountId_Id", "Stores");
    }
}
