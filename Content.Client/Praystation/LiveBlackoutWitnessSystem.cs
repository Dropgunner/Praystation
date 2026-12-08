using System.Net;
using Content.Shared.Light;
using Robust.Client.GameObjects;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Praystation;

/// <summary>Samples the real client-side light appearance in an isolated lab client's UserData.</summary>
public sealed partial class LiveBlackoutWitnessSystem : EntitySystem
{
    private static readonly ResPath Target = new("/praystation-witness-target.txt");

    [Dependency] private IClientNetManager _net = default!;
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;

    private NetEntity? _fixture;
    private int _port;
    private TimeSpan _nextPoll;
    private int _observations;
    private bool? _last;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextPoll || _observations >= 12
            || _net.ServerChannel?.RemoteEndPoint is not { } endpoint
            || !endpoint.Address.Equals(IPAddress.Loopback))
            return;

        _nextPoll = _timing.CurTime + TimeSpan.FromMilliseconds(50);
        var storage = _resources.UserData;
        if (_fixture is null)
        {
            // The runner creates this sentinel only in the disposable client's scoped filesystem.
            if (!storage.Exists(Target))
                return;
            using var reader = storage.OpenText(Target);
            if (!int.TryParse(reader.ReadLine(), out _port) || _port is < 1024 or > 65535
                || !NetEntity.TryParse(reader.ReadLine(), out var netId))
                return;
            _fixture = netId;
        }

        if (endpoint.Port != _port || !TryGetEntity(_fixture, out var entity)
            || !TryComp<PointLightComponent>(entity, out var light)
            || !_appearance.TryGetData<PoweredLightState>(entity.Value, PoweredLightVisuals.BulbState, out var appearance))
            return;
        var lit = appearance == PoweredLightState.On;
        // Don't sample while appearance and light emission updates are still catching up.
        if (lit != light.Enabled || _last == lit)
            return;
        var pending = new ResPath($"/praystation-witness-{_observations}.tmp");
        using (var writer = storage.OpenWriteText(pending))
            writer.Write(lit ? "true" : "false");
        storage.Rename(pending, new ResPath($"/praystation-witness-{_observations}.json"));
        _last = lit;
        _observations++;
    }
}
