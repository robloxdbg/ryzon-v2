using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class UserSettings : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Settings",
                table: "users",
                type: "text",
                nullable: false,
                defaultValue: "");
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Settings",
                table: "users");
        }
    }
}
