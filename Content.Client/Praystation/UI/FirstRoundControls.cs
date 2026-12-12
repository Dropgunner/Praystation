using System.Linq;

using Content.Shared.Input;
using Robust.Client.Input;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace Content.Client.Praystation.UI;

/// <summary>An optional reference; it does not bind or intercept gameplay commands.</summary>
public sealed class FirstRoundControls : BoxContainer
{
    [Dependency] private IInputManager _input = default!;

    private static readonly (string Label, BoundKeyFunction[] Commands)[] Rows =
    [
        ("praystation-controls-move", [EngineKeyFunctions.MoveUp, EngineKeyFunctions.MoveLeft,
            EngineKeyFunctions.MoveDown, EngineKeyFunctions.MoveRight]),
        ("praystation-controls-interact", [EngineKeyFunctions.Use]),
        ("praystation-controls-examine", [ContentKeyFunctions.ExamineEntity]),
        ("praystation-controls-swap", [ContentKeyFunctions.SwapHands]),
        ("praystation-controls-drop", [ContentKeyFunctions.Drop]),
        ("praystation-controls-inventory", [ContentKeyFunctions.OpenInventoryMenu]),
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
                return;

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

            var tip = new RichTextLabel { MaxWidth = 240 };
            tip.SetMessage(Loc.GetString("praystation-controls-first-task"));
            body.AddChild(tip);
        };
        AddChild(toggle);
        AddChild(panel);
    }
}
