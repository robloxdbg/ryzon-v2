using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Sold-out items go off sale (Site/Stock/Stock.cs): backfill items that sold out before that rule.
[DbContext(typeof(AppDb))]
[Migration("20261216000900_Stock")]
public class StockSoldOutOffsale : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.Stock.Schema);
}
