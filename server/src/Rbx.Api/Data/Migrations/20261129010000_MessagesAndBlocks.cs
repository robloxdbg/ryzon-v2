using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    [DbContext(typeof(AppDb))]
    [Migration("20261129010000_MessagesAndBlocks")]
    public partial class MessagesAndBlocks : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "Email", table: "users", type: "text", nullable: true);
            migrationBuilder.AddColumn<int>(name: "Gender", table: "users", type: "integer", nullable: false, defaultValue: 1);

            migrationBuilder.AddColumn<long>(name: "SenderId", table: "system_messages", type: "bigint", nullable: true);
            migrationBuilder.CreateIndex(name: "IX_system_messages_SenderId_Id", table: "system_messages", columns: new[] { "SenderId", "Id" });
            migrationBuilder.AddForeignKey(name: "FK_system_messages_users_SenderId", table: "system_messages", column: "SenderId",
                principalTable: "users", principalColumn: "Id", onDelete: ReferentialAction.Cascade);

            migrationBuilder.CreateTable(
                name: "user_blocks",
                columns: table => new
                {
                    BlockerId = table.Column<long>(type: "bigint", nullable: false),
                    BlockedId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_blocks", x => new { x.BlockerId, x.BlockedId });
                    table.ForeignKey(name: "FK_user_blocks_users_BlockerId", column: x => x.BlockerId, principalTable: "users", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(name: "FK_user_blocks_users_BlockedId", column: x => x.BlockedId, principalTable: "users", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                });
            migrationBuilder.CreateIndex(name: "IX_user_blocks_BlockedId", table: "user_blocks", column: "BlockedId");
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Email", table: "users");
            migrationBuilder.DropColumn(name: "Gender", table: "users");
            migrationBuilder.DropTable(name: "user_blocks");
            migrationBuilder.DropForeignKey(name: "FK_system_messages_users_SenderId", table: "system_messages");
            migrationBuilder.DropIndex(name: "IX_system_messages_SenderId_Id", table: "system_messages");
            migrationBuilder.DropColumn(name: "SenderId", table: "system_messages");
        }
    }
}
