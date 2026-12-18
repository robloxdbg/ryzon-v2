using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class GroupShout : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ShoutBody",
                table: "groups",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShoutCreatedAt",
                table: "groups",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ShoutPosterId",
                table: "groups",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShoutUpdatedAt",
                table: "groups",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanPostShout",
                table: "group_roles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_groups_ShoutPosterId",
                table: "groups",
                column: "ShoutPosterId");

            migrationBuilder.AddForeignKey(
                name: "FK_groups_users_ShoutPosterId",
                table: "groups",
                column: "ShoutPosterId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_groups_users_ShoutPosterId",
                table: "groups");

            migrationBuilder.DropIndex(
                name: "IX_groups_ShoutPosterId",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "ShoutBody",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "ShoutCreatedAt",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "ShoutPosterId",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "ShoutUpdatedAt",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "CanPostShout",
                table: "group_roles");
        }
    }
}
