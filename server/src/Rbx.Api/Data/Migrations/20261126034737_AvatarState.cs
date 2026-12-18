using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class AvatarState : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "SourceAssetId",
                table: "catalog_items",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "user_avatars",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    AvatarType = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    HeadColorId = table.Column<int>(type: "integer", nullable: false),
                    TorsoColorId = table.Column<int>(type: "integer", nullable: false),
                    RightArmColorId = table.Column<int>(type: "integer", nullable: false),
                    LeftArmColorId = table.Column<int>(type: "integer", nullable: false),
                    RightLegColorId = table.Column<int>(type: "integer", nullable: false),
                    LeftLegColorId = table.Column<int>(type: "integer", nullable: false),
                    Height = table.Column<double>(type: "double precision", nullable: false),
                    Width = table.Column<double>(type: "double precision", nullable: false),
                    Head = table.Column<double>(type: "double precision", nullable: false),
                    Depth = table.Column<double>(type: "double precision", nullable: false),
                    Proportion = table.Column<double>(type: "double precision", nullable: false),
                    BodyType = table.Column<double>(type: "double precision", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_avatars", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_user_avatars_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_worn_items",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    CatalogItemId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_worn_items", x => new { x.UserId, x.CatalogItemId });
                    table.ForeignKey(
                        name: "FK_user_worn_items_catalog_items_CatalogItemId",
                        column: x => x.CatalogItemId,
                        principalTable: "catalog_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_worn_items_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_worn_items_CatalogItemId",
                table: "user_worn_items",
                column: "CatalogItemId");
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_avatars");

            migrationBuilder.DropTable(
                name: "user_worn_items");

            migrationBuilder.DropColumn(
                name: "SourceAssetId",
                table: "catalog_items");
        }
    }
}
