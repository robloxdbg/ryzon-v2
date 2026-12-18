using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Staff "post announcement" requests for anti-sniping drops (Site/Drops/DropAnnouncements.cs).
[DbContext(typeof(AppDb))]
[Migration("20261216001310_DropAnnouncements")]
public class DropAnnouncementRequests : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.DropAnnouncements.Schema);
}
