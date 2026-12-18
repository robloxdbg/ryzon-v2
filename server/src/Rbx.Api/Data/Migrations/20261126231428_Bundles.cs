using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class Bundles : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BundleType",
                table: "catalog_items",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bundle_items",
                columns: table => new
                {
                    BundleId = table.Column<long>(type: "bigint", nullable: false),
                    CatalogItemId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bundle_items", x => new { x.BundleId, x.CatalogItemId });
                    table.ForeignKey(
                        name: "FK_bundle_items_catalog_items_BundleId",
                        column: x => x.BundleId,
                        principalTable: "catalog_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_bundle_items_catalog_items_CatalogItemId",
                        column: x => x.CatalogItemId,
                        principalTable: "catalog_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bundle_items_CatalogItemId",
                table: "bundle_items",
                column: "CatalogItemId");
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bundle_items");

            migrationBuilder.DropColumn(
                name: "BundleType",
                table: "catalog_items");
        }
    }
}
