using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class CatalogInventoryNotificationsPremium : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PremiumTier",
                table: "users");

            migrationBuilder.AddColumn<bool>(
                name: "InventoryPublic",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "catalog_items",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemType = table.Column<int>(type: "integer", nullable: false),
                    AssetTypeId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatorType = table.Column<int>(type: "integer", nullable: false),
                    CreatorTargetId = table.Column<long>(type: "bigint", nullable: false),
                    IsForSale = table.Column<bool>(type: "boolean", nullable: false),
                    PriceRobux = table.Column<long>(type: "bigint", nullable: true),
                    PremiumOnly = table.Column<bool>(type: "boolean", nullable: false),
                    TotalQuantity = table.Column<int>(type: "integer", nullable: true),
                    RemainingQuantity = table.Column<int>(type: "integer", nullable: true),
                    OffSaleAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FavoriteCount = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_items", x => x.Id);
                    table.CheckConstraint("ck_item_price", "\"PriceRobux\" IS NULL OR \"PriceRobux\" >= 0");
                    table.CheckConstraint("ck_item_sale_has_price", "NOT \"IsForSale\" OR \"PriceRobux\" IS NOT NULL");
                    table.CheckConstraint("ck_item_stock", "\"RemainingQuantity\" IS NULL OR (\"RemainingQuantity\" >= 0 AND \"RemainingQuantity\" <= \"TotalQuantity\")");
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Category = table.Column<int>(type: "integer", nullable: false),
                    ActorUserId = table.Column<long>(type: "bigint", nullable: true),
                    GroupId = table.Column<long>(type: "bigint", nullable: true),
                    CatalogItemId = table.Column<long>(type: "bigint", nullable: true),
                    Amount = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReadAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_notifications_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "premium_memberships",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Tier = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CurrentPeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RenewalEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LastStipendPeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_premium_memberships", x => x.UserId);
                    table.CheckConstraint("ck_premium_tier", "\"Tier\" IN (450, 1000, 2200)");
                    table.ForeignKey(
                        name: "FK_premium_memberships_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_assets",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    CatalogItemId = table.Column<long>(type: "bigint", nullable: false),
                    Acquisition = table.Column<int>(type: "integer", nullable: false),
                    SerialNumber = table.Column<int>(type: "integer", nullable: true),
                    PurchaseTransactionId = table.Column<long>(type: "bigint", nullable: true),
                    PricePaid = table.Column<long>(type: "bigint", nullable: false),
                    AcquiredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_assets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_user_assets_catalog_items_CatalogItemId",
                        column: x => x.CatalogItemId,
                        principalTable: "catalog_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_user_assets_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_items_AssetTypeId",
                table: "catalog_items",
                column: "AssetTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_items_CreatedAt",
                table: "catalog_items",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_items_CreatorType_CreatorTargetId",
                table: "catalog_items",
                columns: new[] { "CreatorType", "CreatorTargetId" });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_UserId_Id",
                table: "notifications",
                columns: new[] { "UserId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_UserId_ReadAt",
                table: "notifications",
                columns: new[] { "UserId", "ReadAt" });

            migrationBuilder.CreateIndex(
                name: "IX_user_assets_CatalogItemId_SerialNumber",
                table: "user_assets",
                columns: new[] { "CatalogItemId", "SerialNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_user_assets_UserId_CatalogItemId",
                table: "user_assets",
                columns: new[] { "UserId", "CatalogItemId" },
                unique: true);
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "premium_memberships");

            migrationBuilder.DropTable(
                name: "user_assets");

            migrationBuilder.DropTable(
                name: "catalog_items");

            migrationBuilder.DropColumn(
                name: "InventoryPublic",
                table: "users");

            migrationBuilder.AddColumn<int>(
                name: "PremiumTier",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
