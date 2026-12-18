using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Profile sales statistics (Site/SalesStats/SalesStats.cs): partial indexes over the buyer-side sale rows.
[DbContext(typeof(AppDb))]
[Migration("20261216000600_SalesStats")]
public class SalesStatsIndexes : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.SalesStats.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP INDEX IF EXISTS "IX_transactions_sales_seller_user"; DROP INDEX IF EXISTS "IX_transactions_sales_seller_group";
        """);
}
