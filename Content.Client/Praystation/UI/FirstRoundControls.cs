using System.Linq;
using Content.Client.CharacterInfo;
using Content.Shared.Input;
using Content.Shared.Roles;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.Praystation.UI;

/// <summary>An optional reference; it does not bind or intercept gameplay commands.</summary>
public sealed partial class FirstRoundControls : BoxContainer
{
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _players = default!;
    private CharacterInfoSystem? _subscribed;
    private readonly RichTextLabel _tip = new() { MaxWidth = 255 };
    private readonly RichTextLabel _examine = new() { MaxWidth = 255 };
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

    private void OnBindingChanged(IKeyBinding binding)
    {
        if (binding.Function == ContentKeyFunctions.ExamineEntity)
            UpdateExamine();
    }

    private void UpdateExamine()
    {
        _examine.Visible = _input.TryGetKeyBinding(ContentKeyFunctions.ExamineEntity, out var binding);
        if (binding == null)
            return;

        _examine.SetMessage(Loc.GetString("praystation-controls-examine", ("keys", Shortcut(binding))));
    }

    private string Shortcut(IKeyBinding binding)
    {
        var keys = new[] { binding.Mod3, binding.Mod2, binding.Mod1, binding.BaseKey };
        return string.Join("+", keys.Where(key => key != Keyboard.Key.Unknown).Select(key =>
            key == Keyboard.Key.MouseLeft ? Loc.GetString("praystation-interaction-click") :
            _input.GetKeyName(key) is { Length: > 0 } name ? name : key.ToString()));
    }

    private void StopListening()
    {
        _input.OnKeyBindingAdded -= OnBindingChanged;
        _input.OnKeyBindingRemoved -= OnBindingChanged;
        _input.OnInputModeChanged -= UpdateExamine;
        if (_subscribed == null)
            return;
        _subscribed.OnCharacterUpdate -= OnCharacterUpdate;
        _players.LocalPlayerDetached -= OnLocalPlayerDetached;
        _subscribed = null;
    }

    protected override void ExitedTree()
    {
        StopListening();
        Outline(null);
        base.ExitedTree();
    }

    private static readonly (string Label, BoundKeyFunction[] Commands)[] Rows =
    [
        ("praystation-controls-move", [EngineKeyFunctions.MoveUp, EngineKeyFunctions.MoveLeft,
            EngineKeyFunctions.MoveDown, EngineKeyFunctions.MoveRight]),
        ("praystation-controls-interact", [EngineKeyFunctions.Use]),
        ("praystation-controls-activate", [ContentKeyFunctions.ActivateItemInWorld]),
        ("praystation-controls-held-use", [ContentKeyFunctions.UseItemInHand]),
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
        // Leave room for chat and actions in both HUD layouts, even with long custom bindings.
        var scroll = new ScrollContainer
        {
            SetHeight = 260,
            SetWidth = 275,
            HScrollEnabled = false,
            Children = { body },
        };
        var panel = new PanelContainer { Visible = false, Children = { scroll }, StyleClasses = { "BackgroundPanel" } };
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
            scroll.VScroll = 0;
            _tip.SetMessage(Loc.GetString(TaskKey(null)));
            body.AddChild(_tip);
            UpdateExamine();
            _input.OnKeyBindingAdded += OnBindingChanged;
            _input.OnKeyBindingRemoved += OnBindingChanged;
            _input.OnInputModeChanged += UpdateExamine;
            body.AddChild(_examine);
            body.AddChild(new Content.Client.UserInterface.Controls.Separator());
            foreach (var (label, commands) in Rows)
            {
                var keys = string.Join(" / ", commands.Select(command =>
                    _input.TryGetKeyBinding(command, out var binding)
                        ? binding.GetKeyString()
                        : Loc.GetString("praystation-controls-unbound")));
                var line = new RichTextLabel { MaxWidth = 255 };
                var text = Loc.GetString("praystation-controls-row", ("action", Loc.GetString(label)), ("keys", keys));
                line.SetMessage(FormattedMessage.FromUnformatted(text));
                body.AddChild(line);
            }

            if (_players.LocalEntity != null && _entities.TrySystem<CharacterInfoSystem>(out var characterInfo))
            {
                _subscribed = characterInfo;
                characterInfo.OnCharacterUpdate += OnCharacterUpdate;
                _players.LocalPlayerDetached += OnLocalPlayerDetached;
                characterInfo.RequestCharacterInfo();
            }
        };
        AddGuide();
        AddChild(toggle);
        AddChild(panel);
    }
}
