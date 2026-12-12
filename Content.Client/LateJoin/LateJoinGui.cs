using System.Linq;
using System.Numerics;
using Content.Client.CrewManifest;
using Content.Client.GameTicking;
using Content.Client.Lobby;
using Content.Client.UserInterface.Controls;
using Content.Client.Players.PlayTimeTracking;
using Content.Client.Praystation.UI;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.Console;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client.LateJoin
{
    public sealed partial class LateJoinGui : DefaultWindow
    {
        [Dependency] private IPrototypeManager _prototypeManager = default!;
        [Dependency] private IClientConsoleHost _consoleHost = default!;
        [Dependency] private IConfigurationManager _configManager = default!;
        [Dependency] private IEntitySystemManager _entitySystem = default!;
        [Dependency] private JobRequirementsManager _jobRequirements = default!;
        [Dependency] private IClientPreferencesManager _preferencesManager = default!;
        [Dependency] private ILogManager _logManager = default!;

        public event Action<(NetEntity, string)> SelectedId;

        private readonly ClientGameTicker _gameTicker;
        private readonly SpriteSystem _sprites;
        private readonly CrewManifestSystem _crewManifest;
        private readonly ISawmill _sawmill;

        private readonly Dictionary<NetEntity, Dictionary<string, List<JobButton>>> _jobButtons = new();
        private readonly Dictionary<NetEntity, Dictionary<string, BoxContainer>> _jobCategories = new();
        private readonly Dictionary<NetEntity, ScrollContainer> _jobLists = new();
        private readonly Dictionary<NetEntity, Button> _stationButtons = new();
        private readonly LineEdit _search;
        private readonly Label _empty;
        private readonly RichTextLabel _details;
        private readonly Button _join;
        private readonly BoxContainer _stations;
        private NetEntity? _activeStation;
        private (NetEntity Station, string Job)? _selected;

        private readonly Control _base;

        public LateJoinGui()
        {
            MinSize = new Vector2(325, 360);
            SetSize = new Vector2(460, 580);
            IoCManager.InjectDependencies(this);
            _sprites = _entitySystem.GetEntitySystem<SpriteSystem>();
            _crewManifest = _entitySystem.GetEntitySystem<CrewManifestSystem>();
            _gameTicker = _entitySystem.GetEntitySystem<ClientGameTicker>();
            _sawmill = _logManager.GetSawmill("latejoin.panel");

            Title = Loc.GetString("late-join-gui-title");

            _base = new BoxContainer()
            {
                Orientation = LayoutOrientation.Vertical,
                VerticalExpand = true,
            };

            var content = new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
                SeparationOverride = 8,
                Margin = new Thickness(10),
            };
            ContentsContainer.AddChild(content);
            content.AddChild(new Label { Text = Loc.GetString("praystation-jobs-heading"), StyleClasses = { "LabelBig" } });
            _search = new LineEdit { PlaceHolder = Loc.GetString("praystation-jobs-search"), MinHeight = 32 };
            _search.OnTextChanged += _ => ApplyFilter();
            content.AddChild(_search);
            _stations = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 4 };
            content.AddChild(_stations);
            _empty = new Label { Visible = false, Margin = new Thickness(4) };
            content.AddChild(_empty);
            content.AddChild(_base);
            _details = new RichTextLabel { MaxWidth = 405 };
            content.AddChild(_details);
            _join = new Button { StyleClasses = { "ButtonBig", "positive" }, MinHeight = 38, Disabled = true };
            _join.OnPressed += _ =>
            {
                if (_selected is { } selected && !_join.Disabled && !_gameTicker.DisallowedLateJoin)
                    SelectedId?.Invoke(selected);
            };
            content.AddChild(_join);

            OnOpen += () => _search.GrabKeyboardFocus();

            SelectedId += x =>
            {
                var (station, jobId) = x;
                _sawmill.Info($"Late joining as ID: {jobId}");
                _consoleHost.ExecuteCommand($"joingame {CommandParsing.Escape(jobId)} {station}");
                Close();
            };

        }

        protected override void EnteredTree()
        {
            base.EnteredTree();
            _jobRequirements.Updated += RebuildUI;
            _gameTicker.LobbyJobsAvailableUpdated += JobsAvailableUpdated;
            _gameTicker.LobbyLateJoinStatusUpdated += UpdateSelection;
            RebuildUI();
        }

        protected override void ExitedTree()
        {
            _jobRequirements.Updated -= RebuildUI;
            _gameTicker.LobbyJobsAvailableUpdated -= JobsAvailableUpdated;
            _gameTicker.LobbyLateJoinStatusUpdated -= UpdateSelection;
            base.ExitedTree();
        }

        private void RebuildUI()
        {
            _base.RemoveAllChildren();
            _stations.RemoveAllChildren();
            _jobLists.Clear();
            _stationButtons.Clear();
            _jobButtons.Clear();
            _jobCategories.Clear();

            foreach (var (id, name) in _gameTicker.StationNames)
            {
                var jobList = new BoxContainer
                {
                    Orientation = LayoutOrientation.Vertical,
                    Margin = new Thickness(0, 0, 5f, 0),
                };

                if (!_gameTicker.JobsAvailable.TryGetValue(id, out var stationAvailable))
                    continue;

                var stationRow = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 6 };
                var stationButton = new Button { Text = name, ToggleMode = true, HorizontalExpand = true };
                _stationButtons.Add(id, stationButton);
                stationRow.AddChild(stationButton);
                _stations.AddChild(stationRow);
                stationButton.OnPressed += _ =>
                {
                    if (_activeStation != id)
                        _selected = null;
                    _activeStation = id;
                    ApplyFilter();
                };

                if (_configManager.GetCVar(CCVars.CrewManifestWithoutEntity))
                {
                    var manifest = new Button { Text = Loc.GetString("crew-manifest-button-label") };
                    manifest.OnPressed += _ => _crewManifest.RequestCrewManifest(id);
                    stationRow.AddChild(manifest);
                }

                var jobListScroll = new ScrollContainer { VerticalExpand = true, Children = { jobList }, Visible = false };
                _jobLists.Add(id, jobListScroll);
                _base.AddChild(jobListScroll);

                var firstCategory = true;
                var departments = _prototypeManager.EnumeratePrototypes<DepartmentPrototype>().ToArray();
                Array.Sort(departments, DepartmentUIComparer.Instance);

                _jobButtons[id] = new Dictionary<string, List<JobButton>>();
                _jobCategories[id] = new Dictionary<string, BoxContainer>();

                foreach (var department in departments)
                {
                    var departmentName = Loc.GetString(department.Name);
                    var jobsAvailable = new List<JobPrototype>();

                    foreach (var jobId in department.Roles)
                    {
                        if (!stationAvailable.ContainsKey(jobId))
                            continue;

                        jobsAvailable.Add(_prototypeManager.Index<JobPrototype>(jobId));
                    }

                    if (JobUIComparer.TryCreate(
                            _prototypeManager,
                            _gameTicker.JobWeightsByStation.GetValueOrDefault(id),
                            out var comparer))
                    {
                        jobsAvailable.Sort(comparer);
                    }

                    // Do not display departments with no jobs available.
                    if (jobsAvailable.Count == 0)
                        continue;

                    var category = new BoxContainer
                    {
                        Orientation = LayoutOrientation.Vertical,
                        Name = department.ID,
                        ToolTip = Loc.GetString("late-join-gui-jobs-amount-in-department-tooltip",
                            ("departmentName", departmentName))
                    };

                    if (firstCategory)
                    {
                        firstCategory = false;
                    }
                    else
                    {
                        category.AddChild(new Control
                        {
                            MinSize = new Vector2(0, 23),
                        });
                    }

                    category.AddChild(new PanelContainer
                    {
                        Children =
                        {
                            new Label
                            {
                                StyleClasses = { "LabelBig" },
                                Text = Loc.GetString("late-join-gui-department-jobs-label", ("departmentName", departmentName))
                            }
                        }
                    });

                    _jobCategories[id][department.ID] = category;
                    jobList.AddChild(category);

                    foreach (var prototype in jobsAvailable)
                    {
                        var value = stationAvailable[prototype.ID];

                        var jobLabel = new Label
                        {
                            Margin = new Thickness(5f, 0, 0, 0)
                        };

                        var jobButton = new JobButton(jobLabel, prototype.ID, prototype.LocalizedName, value);

                        var jobSelector = new BoxContainer
                        {
                            Orientation = LayoutOrientation.Horizontal,
                            HorizontalExpand = true
                        };

                        var icon = new TextureRect
                        {
                            TextureScale = new Vector2(2, 2),
                            VerticalAlignment = VAlignment.Center
                        };

                        var jobIcon = _prototypeManager.Index(prototype.Icon);
                        icon.Texture = _sprites.Frame0(jobIcon.Icon);
                        jobSelector.AddChild(icon);

                        jobSelector.AddChild(jobLabel);
                        jobButton.AddChild(jobSelector);
                        category.AddChild(jobButton);

                        jobButton.DepartmentName = departmentName;
                        jobButton.MinHeight = 34;
                        jobButton.OnPressed += _ =>
                        {
                            _selected = (id, jobButton.JobId);
                            UpdateSelection();
                        };

                        if (!_jobRequirements.IsAllowed(prototype, (HumanoidCharacterProfile?)_preferencesManager.Preferences?.SelectedCharacter, out var reason))
                        {
                            jobButton.Disabled = true;
                            jobButton.JobLabel.Text = Loc.GetString("praystation-jobs-locked", ("job", prototype.LocalizedName));

                            if (!reason.IsEmpty)
                            {
                                var tooltip = new Tooltip();
                                tooltip.SetMessage(reason);
                                jobButton.TooltipSupplier = _ => tooltip;
                            }

                            jobSelector.AddChild(new TextureRect
                            {
                                TextureScale = new Vector2(0.4f, 0.4f),
                                Stretch = TextureRect.StretchMode.KeepCentered,
                                Texture = _sprites.Frame0(new SpriteSpecifier.Texture(new ("/Textures/Interface/Nano/lock.svg.192dpi.png"))),
                                HorizontalExpand = true,
                                HorizontalAlignment = HAlignment.Right,
                            });
                        }
                        else if (value == 0)
                        {
                            jobButton.Disabled = true;
                            jobButton.JobLabel.Text = Loc.GetString("praystation-jobs-full", ("job", prototype.LocalizedName));
                        }

                        if (!_jobButtons[id].ContainsKey(prototype.ID))
                        {
                            _jobButtons[id][prototype.ID] = new List<JobButton>();
                        }

                        _jobButtons[id][prototype.ID].Add(jobButton);
                    }
                }
            }
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            if (_activeStation is not { } current || !_jobLists.ContainsKey(current))
                _activeStation = _jobLists.Count == 0 ? null : _jobLists.Keys.First();

            foreach (var (station, scroll) in _jobLists)
            {
                scroll.Visible = station == _activeStation;
                _stationButtons[station].Pressed = scroll.Visible;
            }

            var any = false;
            if (_activeStation is { } active)
            {
                foreach (var group in _jobButtons[active].Values)
                {
                    foreach (var item in group)
                    {
                        item.Visible = JobSearch.Matches(_search.Text, item.JobLocalisedName, item.DepartmentName);
                        any |= item.Visible;
                    }
                }
                foreach (var category in _jobCategories[active].Values)
                    category.Visible = category.Children.OfType<JobButton>().Any(button => button.Visible);
            }

            _empty.Visible = !any;
            _empty.Text = Loc.GetString(_activeStation == null ? "praystation-jobs-no-station"
                : string.IsNullOrWhiteSpace(_search.Text) ? "praystation-jobs-no-openings" : "praystation-jobs-no-match");
            UpdateSelection();
        }

        private void UpdateSelection()
        {
            JobButton? chosen = null;
            foreach (var (station, groups) in _jobButtons)
            {
                foreach (var (job, items) in groups)
                {
                    foreach (var item in items)
                    {
                        item.Pressed = !item.Disabled && item.Visible && _activeStation == station
                            && _selected is { } selected && selected.Station == station && selected.Job == job;
                        if (item.Pressed)
                            chosen = item;
                    }
                }
            }

            if (chosen == null)
                _selected = null;
            _join.Disabled = chosen == null || _gameTicker.DisallowedLateJoin;
            _join.Text = chosen != null ? Loc.GetString("praystation-jobs-join", ("job", chosen.JobLocalisedName))
                : Loc.GetString("praystation-jobs-select");
            if (chosen == null)
                _details.SetMessage(Loc.GetString("praystation-jobs-instructions"));
            else
                _details.SetMessage(_prototypeManager.Index<JobPrototype>(chosen.JobId).LocalizedDescription
                    ?? chosen.JobLocalisedName);
        }

        private void JobsAvailableUpdated(IReadOnlyDictionary<NetEntity, Dictionary<ProtoId<JobPrototype>, int?>> _) =>
            RebuildUI();

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _jobButtons.Clear();
                _jobCategories.Clear();
            }
        }
    }

    sealed class JobButton : ContainerButton
    {
        public Label JobLabel { get; }
        public string JobId { get; }
        public string JobLocalisedName { get; }
        public string DepartmentName { get; set; } = string.Empty;
        public int? Amount { get; private set; }
        private bool _initialised = false;

        public JobButton(Label jobLabel, ProtoId<JobPrototype> jobId, string jobLocalisedName, int? amount)
        {
            JobLabel = jobLabel;
            JobId = jobId;
            JobLocalisedName = jobLocalisedName;
            RefreshLabel(amount);
            AddStyleClass(StyleClassButton);
            ToggleMode = true;
            _initialised = true;
        }

        public void RefreshLabel(int? amount)
        {
            if (Amount == amount && _initialised)
            {
                return;
            }
            Amount = amount;

            JobLabel.Text = Amount != null ?
                Loc.GetString("late-join-gui-job-slot-capped", ("jobName", JobLocalisedName), ("amount", Amount)) :
                Loc.GetString("late-join-gui-job-slot-uncapped", ("jobName", JobLocalisedName));
        }
    }
}
