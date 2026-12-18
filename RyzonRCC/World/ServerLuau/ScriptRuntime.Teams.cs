namespace RyzonRCC.World.ServerLuau;

// Player.Team is the Team whose TeamColor the player has, unless the player is Neutral (as in Roblox).
public sealed partial class ScriptRuntime
{
    IEnumerable<SInst> Teams() => Service("Teams")?.Children.Where(c => c.ClassName == "Team") ?? [];

    int ColorOfTeam(SInst x) => x.Data.Props.GetValueOrDefault("TeamColor") switch
    {
        BrickColorVal c => c.Number,
        null => 1,
        var v => (int)Num(v),
    };

    SInst? TeamOf(SInst player) => GetBool(player, "Neutral", true) ? null
        : Teams().FirstOrDefault(t => ColorOfTeam(t) == GetInt(player, "TeamColor", 194));

    void SetTeam(SInst player, SInst? team)
    {
        var p = player.Data.Props;
        p["Neutral"] = team is null;
        if (team is not null) p["TeamColor"] = ColorOfTeam(team);
        SetState(player, "p", "Neutral", team is null);
        if (team is not null) SetState(player, "p", "TeamColor", new BrickColorVal(ColorOfTeam(team)));
        FireChanged(player, "Neutral");
        FireChanged(player, "TeamColor");
        FireChanged(player, "Team");
    }

    // A joining player goes to the auto-assignable team with the fewest players, before PlayerAdded fires.
    void AssignTeam(SInst player)
    {
        var teams = Teams().Where(t => t.Data.Props.GetValueOrDefault("AutoAssignable") is not false).ToList();
        if (teams.Count == 0) return;
        var others = (Service("Players")?.Children ?? []).Where(c => c.ClassName == "Player" && c != player).ToList();
        var team = teams.OrderBy(t => others.Count(o => TeamOf(o) == t)).First();
        SetTeam(player, team);
        SetState(player, "p", "Team", team);
    }
}
