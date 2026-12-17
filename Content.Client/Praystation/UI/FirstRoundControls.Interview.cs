using Content.Client.Examine;
using Content.Client.Graphics;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Input;
using Content.Shared.Interaction;
using Content.Shared.Praystation;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Praystation.UI;

public sealed partial class FirstRoundControls
{
    private static readonly ProtoId<ShaderPrototype> StepShader = "SelectionOutlineInrange";
    private const string OutlineId = "interview-step";
    private readonly Button _guideToggle = new() { Name = "InterviewToggle", Visible = false };
    private readonly PanelContainer _guide = new() { Visible = false, StyleClasses = { "BackgroundPanel" } };
    private readonly RichTextLabel _step = new() { Name = "InterviewStep", MaxWidth = 255, Margin = new Thickness(9) };
    private bool _hidden;
    private SpriteComponent? _outlined;
    private (InterviewStep Step, string Hint, IKeyBinding? Binding)? _lastGuide;

    private void AddGuide()
    {
        _guide.AddChild(_step);
        _guideToggle.OnPressed += _ => _hidden = !_hidden;
        AddChild(_guideToggle);
        AddChild(_guide);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_players.LocalEntity is not { } player || !_entities.TryGetComponent<InterviewGuideComponent>(player, out var guide))
        {
            _guide.Visible = _guideToggle.Visible = _hidden = false;
            Outline(null);
            return;
        }

        if (!_guideToggle.Visible || _guide.Visible == _hidden)
            _guideToggle.Text = Loc.GetString(_hidden ? "praystation-guide-show" : "praystation-guide-hide");
        _guideToggle.Visible = true;
        _guide.Visible = !_hidden;
        if (_hidden)
        {
            Outline(null);
            return;
        }

        var step = guide.Step;
        var command = step == InterviewStep.Breaker ? ContentKeyFunctions.ActivateItemInWorld : EngineKeyFunctions.Use;
        var bound = _input.TryGetKeyBinding(command, out var binding);
        var interaction = _entities.System<SharedInteractionSystem>();
        var blocker = _entities.System<ActionBlockerSystem>();
        var hands = _entities.System<SharedHandsSystem>();
        var needsEmpty = step is InterviewStep.Ask or InterviewStep.Pickup or InterviewStep.Reopen;
        var busy = needsEmpty && (hands.GetActiveHand(player) == null || hands.GetActiveItem(player) != null ||
                                  interaction.TryGetUsedEntity(player, out _));
        var combat = _entities.System<SharedCombatModeSystem>().IsInCombatMode(player);
        var ready = bound && !busy && !combat && guide.Target is { } target &&
                    _entities.TryGetComponent<SpriteComponent>(target, out var sprite) && sprite.Visible &&
                    blocker.CanInteract(player, target) && blocker.CanComplexInteract(player) &&
                    interaction.InRangeAndAccessible(player, target) &&
                    _entities.System<ExamineSystem>().CanExamine(player, target);
        Outline(ready ? _entities.GetComponent<SpriteComponent>(guide.Target!.Value) : null);

        var hint = !bound ? "unbound" : combat ? "combat" : busy ? "empty" : !ready ? "near" : "action";
        if (_lastGuide == (step, hint, binding))
            return;

        _lastGuide = (step, hint, binding);
        var title = step is InterviewStep.Credit or InterviewStep.Reopen ? "restored" : "goal";
        var text = Loc.GetString($"praystation-guide-{title}") + "\n" +
                   Loc.GetString($"praystation-guide-{step.ToString().ToLowerInvariant()}");
        if (step is InterviewStep.Ask or InterviewStep.Pickup or InterviewStep.Install or InterviewStep.Breaker or InterviewStep.Reopen)
        {
            text += "\n" + Loc.GetString($"praystation-guide-{hint}", ("key", binding == null ? "" : Shortcut(binding)));
        }
        _step.SetMessage(text);
    }

    private void Outline(SpriteComponent? next)
    {
        if (_outlined == next)
            return;

        var sprites = _entities.System<SpriteSystem>();
        if (_outlined is { Deleted: false })
            sprites.RemovePostShader(_outlined, OutlineId);
        _outlined = next;
        if (next == null)
            return;

        var shader = IoCManager.Resolve<IPrototypeManager>().Index(StepShader);
        sprites.SetPostShader(next, new SpriteComponent.PostShaderArgs(OutlineId, shader.Instance())
        {
            After = ContentPostShaderIds.AfterBaseEffects,
        });
    }
}
