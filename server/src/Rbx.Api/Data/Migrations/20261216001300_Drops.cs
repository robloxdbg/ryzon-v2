using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Anti-sniping drops (Site/Drops/Drops.cs): drops, drop_announcements, drop_settings.
[DbContext(typeof(AppDb))]
[Migration("20261216001300_Drops")]
public class Drops : Migration
{
    protected override void Up(MigrationBuilder m) { m.Sql(Rbx.Api.Site.Drops.Schema); m.Sql(Rbx.Api.Site.DropTelemetry.Schema); }
}
