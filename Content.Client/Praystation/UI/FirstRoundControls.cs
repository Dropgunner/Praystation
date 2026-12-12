using System.Linq;
using Content.Client.CharacterInfo;
using Content.Shared.Input;
using Content.Shared.Roles;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;

namespace Content.Client.Praystation.UI;

/// <summary>An optional reference; it does not bind or intercept gameplay commands.</summary>
public sealed class FirstRoundControls : BoxContainer
{
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _players = default!;
    private CharacterInfoSystem? _subscribed;
    private readonly RichTextLabel _tip = new() { MaxWidth = 255 };
    internal string? CurrentTaskText => _tip.GetMessage();

    internal static string TaskKey(ProtoId<JobPrototype>? job) => job?.Id switch
    {
        "StationEngineer" => "praystation-controls-engineer-task",
        "Passenger" => "praystation-controls-passenger-task",
        _ => "praystation-controls-first-task",
    };

    private void OnCharacterUpdate(CharacterInfoSystem.CharacterData data)
    {
        if (_players.LocalEntity == data.Entity)
            _tip.SetMessage(Loc.GetString(TaskKey(data.JobId)));
    }

    private void OnLocalPlayerDetached(EntityUid _)
    {
        _tip.SetMessage(Loc.GetString(TaskKey(null)));
        StopListening();
    }

    private void StopListening()
    {
        if (_subscribed == null)
            return;
        _subscribed.OnCharacterUpdate -= OnCharacterUpdate;
        _players.LocalPlayerDetached -= OnLocalPlayerDetached;
        _subscribed = null;
    }

    protected override void ExitedTree()
    {
        StopListening();
        base.ExitedTree();
    }

    private static readonly (string Label, BoundKeyFunction[] Commands)[] Rows =
    [
        ("praystation-controls-move", [EngineKeyFunctions.MoveUp, EngineKeyFunctions.MoveLeft,
            EngineKeyFunctions.MoveDown, EngineKeyFunctions.MoveRight]),
        ("praystation-controls-interact", [EngineKeyFunctions.Use]),
        ("praystation-controls-activate", [ContentKeyFunctions.ActivateItemInWorld]),
        ("praystation-controls-held-use", [ContentKeyFunctions.UseItemInHand]),
        ("praystation-controls-examine", [ContentKeyFunctions.ExamineEntity]),
        ("praystation-controls-zoom", [ContentKeyFunctions.ZoomIn, ContentKeyFunctions.ZoomOut]),
        ("praystation-controls-swap", [ContentKeyFunctions.SwapHands]),
        ("praystation-controls-drop", [ContentKeyFunctions.Drop]),
        ("praystation-controls-inventory", [ContentKeyFunctions.OpenInventoryMenu]),
        ("praystation-controls-store", [ContentKeyFunctions.MoveStoredItem]),
        ("praystation-controls-chat", [ContentKeyFunctions.FocusLocalChat]),
    ];

    public FirstRoundControls()
    {
        IoCManager.InjectDependencies(this);
        Orientation = LayoutOrientation.Vertical;
        HorizontalAlignment = HAlignment.Left;
        SeparationOverride = 4;
        var toggle = new Button
        {
            Text = Loc.GetString("praystation-controls-open"),
            HorizontalAlignment = HAlignment.Left,
            MinHeight = 28,
        };
        var body = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 4, Margin = new Thickness(10) };
        var panel = new PanelContainer { Visible = false, Children = { body }, StyleClasses = { "BackgroundPanel" } };
        toggle.OnPressed += _ =>
        {
            panel.Visible = !panel.Visible;
            toggle.Text = Loc.GetString(panel.Visible ? "praystation-controls-close" : "praystation-controls-open");
            if (!panel.Visible)
            {
                StopListening();
                return;
            }

            body.RemoveAllChildren();
            foreach (var (label, commands) in Rows)
            {
                var keys = string.Join(" / ", commands.Select(command =>
                    _input.TryGetKeyBinding(command, out var binding)
                        ? binding.GetKeyString()
                        : Loc.GetString("praystation-controls-unbound")));
                var line = new Label
                {
                    Text = Loc.GetString("praystation-controls-row", ("action", Loc.GetString(label)), ("keys", keys)),
                };
                body.AddChild(line);
            }

            _tip.SetMessage(Loc.GetString(TaskKey(null)));
            body.AddChild(_tip);
            if (_players.LocalEntity != null && _entities.TrySystem<CharacterInfoSystem>(out var characterInfo))
            {
                _subscribed = characterInfo;
                characterInfo.OnCharacterUpdate += OnCharacterUpdate;
                _players.LocalPlayerDetached += OnLocalPlayerDetached;
                characterInfo.RequestCharacterInfo();
            }
        };
        AddChild(toggle);
        AddChild(panel);
    }
}
