using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class VerifiedBadge : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasVerifiedBadge",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HasVerifiedBadge",
                table: "users");
        }
    }
}
