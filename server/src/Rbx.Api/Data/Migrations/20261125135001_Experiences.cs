using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Rbx.Api.Data.Migrations
{
    
    public partial class Experiences : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "place_ids",
                startValue: 1L);

            migrationBuilder.CreateTable(
                name: "experiences",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RootPlaceId = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "nextval('place_ids')"),
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatorType = table.Column<int>(type: "integer", nullable: false),
                    CreatorTargetId = table.Column<long>(type: "bigint", nullable: false),
                    IsPublic = table.Column<bool>(type: "boolean", nullable: false),
                    MaxPlayers = table.Column<int>(type: "integer", nullable: false),
                    Visits = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_experiences", x => x.Id);
                    table.CheckConstraint("ck_experience_maxplayers", "\"MaxPlayers\" BETWEEN 1 AND 700");
                });

            migrationBuilder.CreateTable(
                name: "experience_votes",
                columns: table => new
                {
                    ExperienceId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Up = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_experience_votes", x => new { x.ExperienceId, x.UserId });
                    table.ForeignKey(
                        name: "FK_experience_votes_experiences_ExperienceId",
                        column: x => x.ExperienceId,
                        principalTable: "experiences",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_experience_votes_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_experience_votes_UserId",
                table: "experience_votes",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_experiences_CreatorType_CreatorTargetId",
                table: "experiences",
                columns: new[] { "CreatorType", "CreatorTargetId" });

            migrationBuilder.CreateIndex(
                name: "IX_experiences_IsPublic_Visits",
                table: "experiences",
                columns: new[] { "IsPublic", "Visits" });

            migrationBuilder.CreateIndex(
                name: "IX_experiences_RootPlaceId",
                table: "experiences",
                column: "RootPlaceId",
                unique: true);
        }

        
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "experience_votes");

            migrationBuilder.DropTable(
                name: "experiences");

            migrationBuilder.DropSequence(
                name: "place_ids");
        }
    }
}
