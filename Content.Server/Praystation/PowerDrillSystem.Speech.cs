using System.Linq;
using System.Text.RegularExpressions;
using Content.Server.Chat.Systems;
using Content.Shared.Praystation;
using Robust.Shared.Map;

namespace Content.Server.Praystation;

// The local provider sees only game vocabulary. No speaker names, IDs or transcript.
internal readonly record struct SpeechChoice(string[] Words, HandoffResult Candidate)
{
    private static readonly HashSet<string> Vocabulary = new(
        "yes yeah sure please thanks thank you can could would will i we need want use have get take borrow spare replacement tube bulb lightbulb light lamp lights hand pass give lend share drop leave put set down floor me us the that it one over here where did is find left place for a to on your yours help with this fix bring mind letting may do".Split(' '));

    // Independent veto: the model cannot authorize an unaddressed or ambiguous mutation.
    internal static SpeechChoice? Evaluate(string message, bool inConversation, bool dropped)
    {
        if (message.Length > 160 || Regex.IsMatch(message, @"[^a-zA-Z ,.?!]"))
            return null;

        var words = message.ToLowerInvariant().Split([' ', ',', '.', '?', '!'], StringSplitOptions.RemoveEmptyEntries);
        var named = words.Length > 0 && words[0] == "mira";
        var tokens = named ? words[1..] : words;
        if ((!named && !inConversation) || tokens.Length is 0 or > 24 || tokens.Any(w => !Vocabulary.Contains(w)))
            return null;

        if (dropped)
            return tokens.Contains("where") ? new(tokens, HandoffResult.Locate) : null;

        var consent = inConversation && tokens[0] is "yes" or "yeah" or "sure";
        var item = tokens.Any(w => w is "tube" or "bulb" or "lightbulb" or "spare" or "replacement") ||
                   inConversation && tokens.Any(w => w is "it" or "one" or "that");
        var request = tokens.Any(w => w is "borrow" or "pass" or "lend" or "give" or "hand" or "drop" or "share" or "need" or "want") ||
                      tokens is ["may" or "can" or "could", "i" or "we", "have" or "get" or "use" or "take", ..];
        if (tokens.Contains("where") || !consent && !(item && request))
            return null;

        return new(tokens, HandoffResult.Offer);
    }
}

public sealed partial class PowerDrillSystem
{
    private TimeSpan _conversationUntil;
    private EntityCoordinates? _dropSite;
    private HandoffResult? _speechCandidate;
    private System.Threading.CancellationTokenSource? _speechCancel;

    private void ClearDecision()
    {
        _speechCancel?.Cancel();
        _speechCancel?.Dispose();
        _speechCancel = null;
        _speechCandidate = null;
        _decision = null;
    }

    private bool Nearby(EntityUid user, EntityUid npc) =>
        _modelPractice?.IsInterview == true && _modelPractice.JointActive() &&
        Exists(user) && Exists(npc) && Transform(user).GridUid == Transform(npc).GridUid &&
        _interaction.InRangeAndAccessible(user, npc) && _blocker.CanInteract(user, npc) &&
        _blocker.CanSpeak(npc);

    private bool StillOnFloor(EntityUid npc, PowerDrillAssistantComponent drill) =>
        _dropSite is { } site && Exists(drill.Bulb) && Transform(drill.Bulb).Coordinates == site &&
        _interaction.InRangeAndAccessible(npc, drill.Bulb) &&
        _interaction.InRangeAndAccessible(drill.Engineer, drill.Bulb);

    private void OnLocalSpeech(Entity<InterviewGuideComponent> player, ref PlayerLocalSpeech speech)
    {
        if (_assistant is not { } npc || !TryComp(npc, out PowerDrillAssistantComponent? drill) ||
            player.Owner != drill.Engineer || !Nearby(player.Owner, npc))
            return;

        var turn = SpeechChoice.Evaluate(speech.Message, _timing.CurTime < _conversationUntil, drill.Released);
        if (turn == null)
        {
            _conversationUntil = TimeSpan.Zero;
            if (_speechCandidate != null)
                _speechCandidate = HandoffResult.Failed;
            return;
        }

        if (_decision != null || (drill.Released ? !StillOnFloor(npc, drill) : !CanRequest(npc, drill, out _breakerOn)))
            return;

        _expires = _timing.CurTime + LocalHandoff.Timeout;
        _speechCandidate = turn.Value.Candidate;
        _speechCancel = new();
        _decision = _modelPractice!.ChooseSpeech(turn.Value, _speechCancel.Token);
        _modelPractice.NotifyTrainee("praystation-joint-pending");
    }
}
