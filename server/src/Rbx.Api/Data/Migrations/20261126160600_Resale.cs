using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class Resale : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ResalePrice",
                table: "user_assets",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RecentAveragePrice",
                table: "catalog_items",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "resale_sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CatalogItemId = table.Column<long>(type: "bigint", nullable: false),
                    UserAssetId = table.Column<long>(type: "bigint", nullable: false),
                    SellerId = table.Column<long>(type: "bigint", nullable: false),
                    BuyerId = table.Column<long>(type: "bigint", nullable: false),
                    Price = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resale_sales", x => x.Id);
                    table.ForeignKey(
                        name: "FK_resale_sales_catalog_items_CatalogItemId",
                        column: x => x.CatalogItemId,
                        principalTable: "catalog_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_resale_sales_CatalogItemId_CreatedAt",
                table: "resale_sales",
                columns: new[] { "CatalogItemId", "CreatedAt" });
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resale_sales");

            migrationBuilder.DropColumn(
                name: "ResalePrice",
                table: "user_assets");

            migrationBuilder.DropColumn(
                name: "RecentAveragePrice",
                table: "catalog_items");
        }
    }
}
