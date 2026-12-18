using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Expansion foundation: the donations ledger (Infrastructure/Donors.cs) that every donor perk reads.
[DbContext(typeof(AppDb))]
[Migration("20261216000100_Foundation")]
public class FoundationTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Infrastructure.Donors.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE IF EXISTS donations;");
}
