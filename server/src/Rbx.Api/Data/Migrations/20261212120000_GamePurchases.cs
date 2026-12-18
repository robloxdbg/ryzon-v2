using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// In-experience purchases (Site/GamePurchases.cs): who owns which game pass, and each developer product purchase as a
// receipt that stays pending until the game's ProcessReceipt grants it (CompletedAt).
[DbContext(typeof(AppDb))]
[Migration("20261212120000_GamePurchases")]
public class GamePurchasesTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE IF NOT EXISTS game_pass_owners (
            "UserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
            "GamePassId" bigint NOT NULL,
            "UniverseId" bigint NOT NULL,
            "PricePaid" bigint NOT NULL,
            "PurchasedAt" timestamp with time zone NOT NULL DEFAULT now(),
            PRIMARY KEY ("UserId", "GamePassId")
        );
        CREATE TABLE IF NOT EXISTS product_receipts (
            "Id" uuid PRIMARY KEY,
            "UserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
            "ProductId" bigint NOT NULL,
            "UniverseId" bigint NOT NULL,
            "PlaceId" bigint NOT NULL,
            "PricePaid" bigint NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
            "CompletedAt" timestamp with time zone NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_product_receipts_pending" ON product_receipts ("UniverseId", "UserId") WHERE "CompletedAt" IS NULL;
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE IF EXISTS product_receipts; DROP TABLE IF EXISTS game_pass_owners;");
}
