using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Server.Roles.Jobs;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Robust.Shared.Configuration;
using Robust.Shared.Console;

namespace Content.Server.Praystation;

/// <summary>Starts the opted-in drill on a private server from a player's console.</summary>
[AdminCommand(AdminFlags.Round | AdminFlags.Spawn)]
public sealed partial class PowerDrillCommand : LocalizedEntityCommands
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private ServerGameTicker _ticker = default!;
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private JobSystem _jobs = default!;
    [Dependency] private PowerDrillSystem _drill = default!;

    public override string Command => "praystation-power-drill";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (!_config.GetCVar(PowerDrillCVars.Enabled))
        {
            shell.WriteError(Loc.GetString("praystation-power-drill-disabled"));
            return;
        }

        if (args.Length > 1)
        {
            shell.WriteError(Help);
            return;
        }

        if (_ticker.RunLevel != GameRunLevel.InRound
            || shell.Player?.AttachedEntity is not { } engineer
            || !_minds.TryGetMind(engineer, out var mind, out _)
            || !_jobs.MindTryGetJob(mind, out var job)
            || job.ID is not ("StationEngineer" or "ChiefEngineer"))
        {
            shell.WriteError(Loc.GetString("praystation-power-drill-requires-engineer"));
            return;
        }

        if (args.Length == 0)
        {
            if (!_drill.TryStartNearby(engineer, out var nearbyError))
                shell.WriteError(Loc.GetString(nearbyError!));
            return;
        }

        if (!NetEntity.TryParse(args[0], out var netFixture) || !EntityManager.TryGetEntity(netFixture, out var fixture))
        {
            shell.WriteError(Loc.GetString("praystation-power-drill-invalid-fixture"));
            return;
        }

        if (!_drill.TryStart(engineer, fixture.Value, out _, out var error))
            shell.WriteError(Loc.GetString(error!));
    }
}

[CVarDefs]
public sealed class PowerDrillCVars
{
    /// <summary>Permit the drill command on a deliberately opted-in playtest server.</summary>
    public static readonly CVarDef<bool> Enabled = CVarDef.Create("praystation.power_drill", false, CVar.SERVERONLY);

    /// <summary>Stage a breaker, switch, or joint handoff fault for an Engineer on a private practice server only.</summary>
    public static readonly CVarDef<string> EngineerPractice = CVarDef.Create("praystation.engineer_practice", "", CVar.SERVERONLY);
}
