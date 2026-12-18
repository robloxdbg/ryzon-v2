using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class ExperiencePlays : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "experience_plays",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    ExperienceId = table.Column<long>(type: "bigint", nullable: false),
                    LastPlayedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SecondsPlayed = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_experience_plays", x => new { x.UserId, x.ExperienceId });
                    table.CheckConstraint("ck_play_seconds", "\"SecondsPlayed\" >= 0");
                    table.ForeignKey(
                        name: "FK_experience_plays_experiences_ExperienceId",
                        column: x => x.ExperienceId,
                        principalTable: "experiences",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_experience_plays_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_experience_plays_ExperienceId",
                table: "experience_plays",
                column: "ExperienceId");

            migrationBuilder.CreateIndex(
                name: "IX_experience_plays_UserId_LastPlayedAt",
                table: "experience_plays",
                columns: new[] { "UserId", "LastPlayedAt" });
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "experience_plays");
        }
    }
}
