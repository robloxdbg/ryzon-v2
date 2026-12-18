using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// EZ Imports: the background import queue (Site/EzImport/EzImport.cs).
[DbContext(typeof(AppDb))]
[Migration("20261216000800_EzImport")]
public class EzImportTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.EzImport.EzImports.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE IF EXISTS ez_import_jobs;");
}
