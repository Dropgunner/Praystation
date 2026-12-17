using Content.Client.Eui;
using Content.Shared.Eui;
using Content.Shared.Praystation;
using JetBrains.Annotations;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.Praystation.UI;

[UsedImplicitly]
public sealed partial class InterviewCreditEui : BaseEui
{
    private readonly DefaultWindow _window = new()
    {
        Name = "InterviewCredit",
        Title = Loc.GetString("praystation-interview-form"),
        Resizable = false,
    };

    public InterviewCreditEui()
    {
        var form = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 10 };
        form.AddChild(new Label { Text = Loc.GetString("praystation-interview-credit") });
        foreach (var share in new[] { false, true })
        {
            var answer = new Button
            {
                Text = Loc.GetString(share ? "praystation-interview-share" : "praystation-interview-take"),
            };
            answer.OnPressed += _ => SendMessage(new InterviewCreditMessage(share));
            form.AddChild(answer);
        }
        _window.Contents.AddChild(form);
        _window.OnClose += OnClose;
    }

    public override void Opened() => _window.OpenCentered();
    private void OnClose() => SendMessage(new CloseEuiMessage());

    public override void Closed()
    {
        _window.OnClose -= OnClose;
        _window.Close();
    }
}
