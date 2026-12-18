using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class Trades : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_user_assets_UserId_CatalogItemId",
                table: "user_assets");

            migrationBuilder.AddColumn<bool>(
                name: "Collectible",
                table: "user_assets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            
            migrationBuilder.Sql("UPDATE user_assets ua SET \"Collectible\" = TRUE FROM catalog_items ci WHERE ci.\"Id\" = ua.\"CatalogItemId\" AND (ci.\"Limited\" <> 0 OR ci.\"TotalQuantity\" IS NOT NULL);");

            migrationBuilder.CreateTable(
                name: "trades",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SenderId = table.Column<long>(type: "bigint", nullable: false),
                    RecipientId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    SenderRobux = table.Column<long>(type: "bigint", nullable: false),
                    RecipientRobux = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trades", x => x.Id);
                    table.ForeignKey(
                        name: "FK_trades_users_RecipientId",
                        column: x => x.RecipientId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_trades_users_SenderId",
                        column: x => x.SenderId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trade_items",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TradeId = table.Column<long>(type: "bigint", nullable: false),
                    UserAssetId = table.Column<long>(type: "bigint", nullable: false),
                    IsSenderSide = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trade_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_trade_items_trades_TradeId",
                        column: x => x.TradeId,
                        principalTable: "trades",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_trade_items_user_assets_UserAssetId",
                        column: x => x.UserAssetId,
                        principalTable: "user_assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_assets_UserId_CatalogItemId",
                table: "user_assets",
                columns: new[] { "UserId", "CatalogItemId" },
                unique: true,
                filter: "NOT \"Collectible\"");

            migrationBuilder.CreateIndex(
                name: "IX_trade_items_TradeId",
                table: "trade_items",
                column: "TradeId");

            migrationBuilder.CreateIndex(
                name: "IX_trade_items_UserAssetId",
                table: "trade_items",
                column: "UserAssetId");

            migrationBuilder.CreateIndex(
                name: "IX_trades_RecipientId_Status",
                table: "trades",
                columns: new[] { "RecipientId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_trades_SenderId_Status",
                table: "trades",
                columns: new[] { "SenderId", "Status" });
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "trade_items");

            migrationBuilder.DropTable(
                name: "trades");

            migrationBuilder.DropIndex(
                name: "IX_user_assets_UserId_CatalogItemId",
                table: "user_assets");

            migrationBuilder.DropColumn(
                name: "Collectible",
                table: "user_assets");

            migrationBuilder.CreateIndex(
                name: "IX_user_assets_UserId_CatalogItemId",
                table: "user_assets",
                columns: new[] { "UserId", "CatalogItemId" },
                unique: true);
        }
    }
}
