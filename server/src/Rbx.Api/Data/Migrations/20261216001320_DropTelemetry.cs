using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Anti-sniping evidence tables (Site/Drops/DropTelemetry.cs): access events, purchase attempts, client telemetry, findings, reviews.
[DbContext(typeof(AppDb))]
[Migration("20261216001320_DropTelemetry")]
public class DropTelemetryTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.DropTelemetry.Schema);
}
