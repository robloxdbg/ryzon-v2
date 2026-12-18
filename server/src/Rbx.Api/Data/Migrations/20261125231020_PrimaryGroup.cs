using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class PrimaryGroup : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "PrimaryGroupId",
                table: "users",
                type: "bigint",
                nullable: true);
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrimaryGroupId",
                table: "users");
        }
    }
}
