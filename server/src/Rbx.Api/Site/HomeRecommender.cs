using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

// Recommended For You, ranked the way Roblox's home page ranks it, rather than by all-time visits:
//
// - people who play what you play also play: games played by the players of your most-played games (co-play)
// - genres and creators you spend your time in
// - what your friends have been playing and have favorited
// - what is being played now: live players and players over the last week, more than lifetime visits
// - how it is rated (Wilson lower bound of the likes, so a few votes don't outrank many)
// - new experiences get a lift for their first weeks
//
// Games you have disliked are left out; games you already play stay, lower (they are in Continue). A small daily
// jitter per player keeps the grid from being the same every visit, and the ranking is spread out so one creator or
// genre doesn't fill a row. Signed-out visitors get the trending and rating part alone.
public static class HomeRecommender
{
    public sealed record Pick(long Id, double Score);

    sealed record Candidate(long Id, long RootPlaceId, CreatorType CreatorType, long CreatorId, string? Genre, long Visits, DateTime CreatedAt);

    const int CandidateLimit = 3000;

    public static async Task<List<Pick>> RankAsync(AppDb db, long? userId, Func<long, long, int> playersNow, int take = 120, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var (candidates, votes, weekly) = await SharedAsync(db, now, ct);
        if (candidates.Count == 0) return [];

        var signals = new Dictionary<long, double[]>();
        double[] Of(long id) => signals.TryGetValue(id, out var s) ? s : signals[id] = new double[Signal.Count];
        foreach (var c in candidates)
        {
            var s = Of(c.Id);
            var (up, down) = votes.GetValueOrDefault(c.Id);
            s[Signal.Rating] = Wilson(up, up + down);
            s[Signal.Trending] = Math.Log(1 + weekly.GetValueOrDefault(c.Id)) + 2 * Math.Log(1 + playersNow(c.Id, c.RootPlaceId));
            s[Signal.Popular] = Math.Log10(1 + c.Visits);
            var age = (now - c.CreatedAt).TotalDays;
            s[Signal.Fresh] = age < 0 ? 1 : Math.Exp(-age / 21);
        }

        var exclude = new HashSet<long>();
        var played = new Dictionary<long, double>();
        if (userId is { } me)
        {
            var mine = await db.ExperiencePlays.AsNoTracking().Where(p => p.UserId == me)
                .Select(p => new { p.ExperienceId, p.SecondsPlayed, p.LastPlayedAt }).ToListAsync(ct);
            foreach (var p in mine) played[p.ExperienceId] = Math.Log(2 + p.SecondsPlayed / 60.0);
            exclude.UnionWith(await db.ExperienceVotes.AsNoTracking().Where(v => v.UserId == me && !v.Up).Select(v => v.ExperienceId).ToListAsync(ct));
            var favorites = await db.ExperienceFavorites.AsNoTracking().Where(f => f.UserId == me).Select(f => f.ExperienceId).ToListAsync(ct);
            foreach (var f in favorites) played[f] = played.GetValueOrDefault(f) + 1;

            // Genres and creators, weighted by your time in them.
            var byId = candidates.ToDictionary(c => c.Id);
            var genres = new Dictionary<string, double>(); var creators = new Dictionary<(CreatorType, long), double>();
            foreach (var (id, w) in played)
                if (byId.TryGetValue(id, out var c))
                {
                    if (c.Genre is { } g) genres[g] = genres.GetValueOrDefault(g) + w;
                    creators[(c.CreatorType, c.CreatorId)] = creators.GetValueOrDefault((c.CreatorType, c.CreatorId)) + w;
                }
            foreach (var c in candidates)
            {
                var s = Of(c.Id);
                if (c.Genre is { } g) s[Signal.Genre] = genres.GetValueOrDefault(g);
                s[Signal.Creator] = creators.GetValueOrDefault((c.CreatorType, c.CreatorId));
            }

            // Friends: what they have played lately (a recent session counts more) and what they favorited.
            var friends = await db.Friendships.AsNoTracking().Where(f => f.UserA == me || f.UserB == me)
                .Select(f => f.UserA == me ? f.UserB : f.UserA).ToListAsync(ct);
            if (friends.Count > 0)
            {
                var month = now.AddDays(-30);
                var friendPlays = await db.ExperiencePlays.AsNoTracking().Where(p => friends.Contains(p.UserId) && p.LastPlayedAt >= month)
                    .Select(p => new { p.ExperienceId, p.LastPlayedAt }).ToListAsync(ct);
                foreach (var p in friendPlays) Of(p.ExperienceId)[Signal.Friends] += Math.Exp(-(now - p.LastPlayedAt).TotalDays / 10);
                var friendFavorites = await db.ExperienceFavorites.AsNoTracking().Where(f => friends.Contains(f.UserId))
                    .Select(f => f.ExperienceId).ToListAsync(ct);
                foreach (var f in friendFavorites) Of(f)[Signal.Friends] += 0.5;
            }

            // Co-play: the other games of the players who share your most-played games, each player's time spread
            // over their games so one heavy player doesn't decide it.
            var seeds = played.OrderByDescending(kv => kv.Value).Take(10).Select(kv => kv.Key).ToList();
            if (seeds.Count > 0)
            {
                var peers = await db.ExperiencePlays.AsNoTracking().Where(p => seeds.Contains(p.ExperienceId) && p.UserId != me)
                    .OrderByDescending(p => p.LastPlayedAt).Select(p => p.UserId).Distinct().Take(500).ToListAsync(ct);
                if (peers.Count > 0)
                {
                    var peerPlays = await db.ExperiencePlays.AsNoTracking().Where(p => peers.Contains(p.UserId) && !seeds.Contains(p.ExperienceId))
                        .Select(p => new { p.UserId, p.ExperienceId, p.SecondsPlayed }).ToListAsync(ct);
                    foreach (var peer in peerPlays.GroupBy(p => p.UserId))
                    {
                        var total = peer.Sum(p => Math.Log(2 + p.SecondsPlayed / 60.0));
                        foreach (var p in peer) Of(p.ExperienceId)[Signal.CoPlay] += Math.Log(2 + p.SecondsPlayed / 60.0) / total;
                    }
                }
            }
        }

        var known = candidates.ToDictionary(c => c.Id);
        var max = new double[Signal.Count];
        foreach (var s in signals.Where(kv => known.ContainsKey(kv.Key)).Select(kv => kv.Value))
            for (var i = 0; i < Signal.Count; i++) max[i] = Math.Max(max[i], s[i]);

        var day = now.Date.DayNumber();
        var scored = new List<(Candidate C, double Score)>();
        foreach (var c in candidates)
        {
            if (exclude.Contains(c.Id)) continue;
            var s = signals[c.Id]; double score = 0;
            for (var i = 0; i < Signal.Count; i++) if (max[i] > 0) score += Signal.Weights[i] * s[i] / max[i];
            if (played.ContainsKey(c.Id)) score *= 0.45;
            score *= 1 + 0.12 * (Jitter(userId ?? 0, day, c.Id) - 0.5);
            scored.Add((c, score));
        }
        return Spread(scored.OrderByDescending(x => x.Score).ThenBy(x => x.C.Id).ToList(), take);
    }

    // The part of the ranking that is the same for everyone (the candidate games, their votes and last week's
    // players): read once a minute and shared, rather than on every home page load.
    sealed record Shared(DateTime At, List<Candidate> Candidates, Dictionary<long, (int Up, int Down)> Votes, Dictionary<long, int> Weekly);
    static Shared? shared;
    static readonly SemaphoreSlim SharedGate = new(1, 1);
    static readonly TimeSpan SharedFor = TimeSpan.FromSeconds(60);

    static async Task<(List<Candidate>, Dictionary<long, (int Up, int Down)>, Dictionary<long, int>)> SharedAsync(AppDb db, DateTime now, CancellationToken ct)
    {
        if (shared is { } s && now - s.At < SharedFor) return (s.Candidates, s.Votes, s.Weekly);
        await SharedGate.WaitAsync(ct);
        try
        {
            if (shared is { } again && now - again.At < SharedFor) return (again.Candidates, again.Votes, again.Weekly);
            var candidates = await db.Experiences.AsNoTracking().Where(e => e.IsPublic)
                .OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(CandidateLimit)
                .Select(e => new Candidate(e.Id, e.RootPlaceId, e.CreatorType, e.CreatorTargetId, e.Genre, e.Visits, e.CreatedAt)).ToListAsync(ct);
            var ids = candidates.Select(c => c.Id).ToList();
            var votes = await db.ExperienceVotes.AsNoTracking().Where(v => ids.Contains(v.ExperienceId))
                .GroupBy(v => v.ExperienceId).Select(g => new { g.Key, Up = g.Count(v => v.Up), Down = g.Count(v => !v.Up) })
                .ToDictionaryAsync(x => x.Key, x => (x.Up, x.Down), ct);
            var week = now.AddDays(-7);
            var weekly = await db.ExperiencePlays.AsNoTracking().Where(p => p.LastPlayedAt >= week && ids.Contains(p.ExperienceId))
                .GroupBy(p => p.ExperienceId).Select(g => new { g.Key, Players = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Players, ct);
            shared = new Shared(now, candidates, votes, weekly);
            return (candidates, votes, weekly);
        }
        finally { SharedGate.Release(); }
    }

    static class Signal
    {
        public const int CoPlay = 0, Genre = 1, Friends = 2, Trending = 3, Rating = 4, Popular = 5, Fresh = 6, Creator = 7, Count = 8;
        public static readonly double[] Weights = [1.3, 0.9, 1.0, 1.1, 0.8, 0.45, 0.35, 0.3];
    }

    // The highest-ranked games in order, held back a little when the last few picks share their creator or genre.
    static List<Pick> Spread(List<(Candidate C, double Score)> ranked, int take)
    {
        var picks = new List<Pick>(); var recent = new List<Candidate>(); var pool = ranked.Take(take * 3).ToList();
        while (picks.Count < take && pool.Count > 0)
        {
            var best = 0; var bestScore = double.MinValue;
            for (var i = 0; i < Math.Min(pool.Count, 25); i++)
            {
                var (c, score) = pool[i];
                if (recent.TakeLast(3).Any(r => r.CreatorType == c.CreatorType && r.CreatorId == c.CreatorId)) score *= 0.7;
                if (c.Genre is not null && recent.TakeLast(2).Count(r => r.Genre == c.Genre) == 2) score *= 0.85;
                if (score > bestScore) { best = i; bestScore = score; }
            }
            var (pick, original) = pool[best];
            pool.RemoveAt(best); recent.Add(pick); picks.Add(new Pick(pick.Id, original));
        }
        return picks;
    }

    // Lower bound of the 95% interval for the share of likes.
    static double Wilson(long up, long n)
    {
        if (n == 0) return 0.5 * 0.6;
        const double z = 1.96;
        var p = (double)up / n;
        return (p + z * z / (2 * n) - z * Math.Sqrt((p * (1 - p) + z * z / (4 * n)) / n)) / (1 + z * z / n);
    }

    static double Jitter(long user, int day, long game)
    {
        // A fixed mix (HashCode.Combine is seeded per process, which would reshuffle the grid on every restart).
        var h = (ulong)user * 0x9E3779B97F4A7C15UL ^ (ulong)day * 0xC2B2AE3D27D4EB4FUL ^ (ulong)game * 0x165667B19E3779F9UL;
        h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
        return (h & 0xFFFFFF) / (double)0xFFFFFF;
    }

    static int DayNumber(this DateTime d) => (int)(d.Ticks / TimeSpan.TicksPerDay);
}
