using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Rbx.Api.Data;





public static class DevSeed
{
    public static async Task RunAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDb>();
        var hasher = sp.GetRequiredService<IPasswordHasher<User>>();
        var password = Environment.GetEnvironmentVariable("DEV_SEED_PASSWORD");
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            throw new InvalidOperationException("Set DEV_SEED_PASSWORD (8+ chars) to seed development accounts.");
        await db.Database.MigrateAsync();
        if (await db.Users.AnyAsync(u => u.Source == RowSource.DevFixture))
        {
            await SeedExperiences(db);
            Console.WriteLine("dev fixtures already present");
            return;
        }

        var names = new[] { "DevTester1", "DevTester2", "DevTester3", "DevTester4" };
        var users = names.Select((n, i) => new User
        {
            Username = n, DisplayName = n, Birthdate = new DateOnly(2000, 1, 1), Robux = 1000, Source = RowSource.DevFixture,
        }).ToList();
        foreach (var u in users) u.PasswordHash = hasher.HashPassword(u, password);
        db.Users.AddRange(users);
        await db.SaveChangesAsync();

        db.Friendships.Add(new Friendship { UserA = users[0].Id, UserB = users[1].Id });
        db.Follows.Add(new Follow { FollowerId = users[2].Id, FolloweeId = users[0].Id });
        db.Transactions.Add(new Transaction { UserId = users[0].Id, Kind = TransactionKind.Adjustment, Description = "Dev fixture starting balance", Amount = 1000, Source = RowSource.DevFixture });

        var g = new Group { Name = "Dev Test Group", Description = "Development fixture group.", OwnerId = users[0].Id, Source = RowSource.DevFixture };
        db.Groups.Add(g);
        await db.SaveChangesAsync();
        var roles = new[] { ("Guest", 0), ("Member", 1), ("Admin", 254), ("Owner", 255) }
            .Select(r => new GroupRole { GroupId = g.Id, Name = r.Item1, Rank = r.Item2, CanPostWall = r.Item2 > 0, CanDeleteWall = r.Item2 >= 254, CanManageMembers = r.Item2 >= 254, CanPostShout = r.Item2 >= 254 }).ToList();
        db.GroupRoles.AddRange(roles);
        await db.SaveChangesAsync();
        db.GroupMembers.AddRange(new GroupMember { GroupId = g.Id, UserId = users[0].Id, RoleId = roles[3].Id }, new GroupMember { GroupId = g.Id, UserId = users[1].Id, RoleId = roles[1].Id });
        await db.SaveChangesAsync();
        
        var items = new List<OperatorCommands.ItemImport>
        {
            new("Dev Fixture Hat", 8, "Development fixture item.", "User", users[0].Id, true, 50),
            new("Dev Fixture Shirt", 11, "Development fixture item.", "User", users[1].Id, true, 5),
            new("Dev Fixture Free Face", 18, "Development fixture item.", "User", users[0].Id, true, 0),
            new("Dev Fixture Offsale Hair", 41, "Development fixture item.", "User", users[0].Id, false, null),
            new("Dev Fixture Limited Back", 46, "Development fixture item.", "Group", g.Id, true, 100, TotalQuantity: 10),
            new("Dev Fixture Premium Hat", 8, "Development fixture item.", "User", users[1].Id, true, 25, PremiumOnly: true),
        };
        await OperatorCommands.ImportItemsAsync(db, items, RowSource.DevFixture);
        await SeedExperiences(db);
        Console.WriteLine($"seeded {users.Count} dev users, 1 dev group, {items.Count} dev catalog items");
    }

    
    static async Task SeedExperiences(AppDb db)
    {
        if (await db.Experiences.AnyAsync(e => e.Source == RowSource.DevFixture)) return;
        var owner = await db.Users.Where(u => u.Source == RowSource.DevFixture).OrderBy(u => u.Id).Select(u => u.Id).FirstAsync();
        var group = await db.Groups.Where(g => g.Source == RowSource.DevFixture).Select(g => g.Id).FirstAsync();
        await OperatorCommands.ImportExperiencesAsync(db,
        [
            new("Dev Fixture Obby", "Development fixture experience.", "User", owner, Genre: "Obby & Platformer"),
            new("Dev Fixture Hangout", "Development fixture experience.", "User", owner, MaxPlayers: 30, Genre: "Social"),
            new("Dev Fixture Group Place", "Development fixture experience.", "Group", group, Genre: "Roleplay & Avatar Sim"),
            new("Dev Fixture Private Place", "Development fixture experience (not public).", "User", owner, IsPublic: false),
        ], RowSource.DevFixture);
    }
}
