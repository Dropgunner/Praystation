using Content.Client.Power.APC.UI;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.IdentityManagement;
using Content.Shared.APC;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Shared.Player;

namespace Content.Client.Power.APC
{
    [UsedImplicitly]
    public sealed class ApcBoundUserInterface : BoundUserInterface
    {
        [ViewVariables]
        private ApcMenu? _menu;

        public ApcBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
        {
        }

        protected override void Open()
        {
            base.Open();
            _menu = this.CreateWindow<ApcMenu>();
            _menu.SetEntity(Owner);
            _menu.OnBreaker += BreakerPressed;

            _menu.Title = Identity.Name(Owner, EntMan);
            _menu.CheckAccess = HasPanelAccess;
            _menu.SetAccessEnabled(HasPanelAccess());
        }

        private bool HasPanelAccess()
        {
            if (PlayerManager.LocalEntity is not { } player || !EntMan.EntityExists(Owner))
                return false;

            if (!EntMan.TryGetComponent<AccessReaderComponent>(Owner, out var reader))
                return true;

            // A UI refresh must not add an entry to the reader's access log.
            var access = EntMan.System<AccessReaderSystem>();
            var items = access.FindPotentialAccessItems(player);
            var tags = access.FindAccessTags(player, items);
            access.FindStationRecordKeys(player, out var records, items);
            return access.IsAllowed(tags, records, Owner, reader);
        }

        protected override void UpdateState(BoundUserInterfaceState state)
        {
            base.UpdateState(state);

            var castState = (ApcBoundInterfaceState) state;
            _menu?.UpdateState(castState);
        }

        public void BreakerPressed()
        {
            SendMessage(new ApcToggleMainBreakerMessage());
        }
    }
}
