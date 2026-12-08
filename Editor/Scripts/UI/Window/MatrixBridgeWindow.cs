#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Feeder.ToolHost;
using Feeder.ToolHost.Common.Model;
using Feeder.MCP.Editor.Activity;
using Feeder.MCP.Editor.Matrix;
using Feeder.MCP.Editor.Utils;
using Feeder.MCP.Runtime.Utils;
using Feeder.Fmp;
using Feeder.Logging;
using Feeder.Rx;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using AgentConfig = Feeder.ToolHost.AgentConfig;
using AuthOption = Feeder.ToolHost.Common.Consts.MCP.Server.AuthOption;
using LogLevel = Feeder.MCP.Runtime.Utils.LogLevel;

namespace Feeder.MCP.Editor.UI
{
    // vtc: bố cục Unity MCP - trạng thái và thông tin bên trái, agent đang chạy bên phải, hàng cấu hình agent dưới cùng
    public class MatrixBridgeWindow : McpWindowBase
    {
        private const string Title = "Unity MCP";
        private static readonly string[] _windowUxmlPaths = EditorAssetLoader.GetEditorAssetPaths("Editor/UI/uxml/MatrixBridge.uxml");
        private static readonly string[] _chipUxmlPaths = EditorAssetLoader.GetEditorAssetPaths("Editor/UI/uxml/BridgeChip.uxml");
        private static readonly string[] _windowUssPaths = EditorAssetLoader.GetEditorAssetPaths("Editor/UI/uss/MatrixBridge.uss");
        private static readonly string[] _phaseClasses =
        {
            "mb-state--offline", "mb-state--linking", "mb-state--online", "mb-state--working", "mb-state--playtest", "mb-state--fault",
        };
        private static readonly LogLevel[] _menuLogLevels =
        {
            LogLevel.Trace, LogLevel.Debug, LogLevel.Info, LogLevel.Warning, LogLevel.Error,
        };
        private static readonly TimeSpan LockCap = TimeSpan.FromMinutes(15);

        private const int MinPort = 1024;
        private const int MaxPort = 65535;
        private const int MaxNoteLength = 72;

        protected override string WindowTitle => Title;
        protected override string[] WindowUxmlPaths => _windowUxmlPaths;
        protected override string[] WindowUssPaths => _windowUssPaths;

        private readonly CompositeDisposable _subscriptions = new();
        private readonly CompositeDisposable _titleSubscription = new();
        private IDisposable? _clientsSubscription;
        private readonly List<VisualElement> _chipViews = new();
        private readonly List<McpClientData> _clients = new();

        private VisualElement? _status;
        private Label? _state;
        private Label? _note;
        private VisualElement? _toggle;
        private Label? _menu;
        private ScrollView? _info;
        private ScrollView? _agents;
        private VisualElement? _chips;
        private TextField? _portField;
        private IVisualElementScheduledItem? _lockTick;
        private IVisualElementScheduledItem? _workingExpiry;

        private BridgePhase _phase = BridgePhase.Offline;
        private bool _previewActive;
        private BridgePhase _previewPhase;
        private int _previewClients;
        private string? _previewFault;
        private bool _dormant;
        private bool _titleDim;
        private string? _version;

        public static MatrixBridgeWindow ShowWindow()
        {
            MatrixActivation.RequestWindow();
            var isNew = !HasOpenInstances<MatrixBridgeWindow>();
            var window = GetWindow<MatrixBridgeWindow>(Title);
            window.SetupWindowWithIcon(dim: window._titleDim);
            window.minSize = new Vector2(220, 150);
            if (isNew)
                window.position = new Rect(window.position.x, window.position.y, 360, 230);
            window.Focus();
            return window;
        }

        public static void ShowWindowVoid() => ShowWindow();

        internal void Preview(BridgePhase phase, int clients, string? fault)
        {
            _previewActive = true;
            _previewPhase = phase;
            _previewClients = clients;
            _previewFault = fault;
            Refresh();
        }

        internal void ClearPreview()
        {
            _previewActive = false;
            Refresh();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            _dormant = MatrixActivation.CloseIfDormant(this);
            if (_dormant)
                return;
            _titleDim = false;
            SetupWindowWithIcon();
            MatrixPluginEditor.ConnectionState
                .ObserveOnCurrentSynchronizationContext()
                .Subscribe(OnTitleState)
                .AddTo(_titleSubscription);
        }

        private void OnTitleState(FmpState state)
        {
            var dim = state != FmpState.Connected;
            if (dim == _titleDim)
                return;
            _titleDim = dim;
            SetupWindowWithIcon(dim: dim);
        }

        private void OnDisable()
        {
            _titleSubscription.Clear();
            Unbind();
        }

        private void OnFocus()
        {
            RefreshChips();
            RefreshDetails();
        }

        public override void CreateGUI()
        {
            if (_dormant)
                return;
            Unbind();
            base.CreateGUI();
        }

        protected override void OnGUICreated(VisualElement root)
        {
            _status = root.Q<VisualElement>("mb-status");
            _state = root.Q<Label>("mb-state");
            _note = root.Q<Label>("mb-note");
            _toggle = root.Q<VisualElement>("mb-toggle");
            _menu = root.Q<Label>("mb-menu");
            _info = root.Q<ScrollView>("mb-info");
            _agents = root.Q<ScrollView>("mb-agents");
            _chips = root.Q<VisualElement>("mb-chips");

            if (_status == null || _state == null || _toggle == null || _info == null || _agents == null || _chips == null)
            {
                Logger.LogError("{method} MatrixBridge.uxml is missing mb-status, mb-state, mb-toggle, mb-info, mb-agents or mb-chips.", nameof(OnGUICreated));
                return;
            }

            _toggle.UnregisterCallback<ClickEvent>(OnToggleClicked);
            _toggle.RegisterCallback<ClickEvent>(OnToggleClicked);
            if (_menu != null)
            {
                _menu.UnregisterCallback<ClickEvent>(OnMenuClicked);
                _menu.RegisterCallback<ClickEvent>(OnMenuClicked);
            }

            BuildChips();
            Bind();
            Refresh();
        }

        private void Bind()
        {
            MatrixPluginEditor.ConnectionState
                .ObserveOnCurrentSynchronizationContext()
                .Subscribe(OnConnectionState)
                .AddTo(_subscriptions);
            McpServerManager.ServerStatus
                .ObserveOnCurrentSynchronizationContext()
                .Subscribe(OnServerStatus)
                .AddTo(_subscriptions);
            Observable.Merge(McpServerManager.PendingNote, McpServerManager.ServerFault, McpServerManager.PortMoveNote)
                .ObserveOnCurrentSynchronizationContext()
                .Subscribe(OnServerNote)
                .AddTo(_subscriptions);
            McpServerManager.LastInstallError
                .ObserveOnCurrentSynchronizationContext()
                .Subscribe(OnInstallError)
                .AddTo(_subscriptions);
            AgentActivity.Changed
                .Subscribe(OnAgentActivity)
                .AddTo(_subscriptions);
            BridgeLock.State
                .ObserveOnCurrentSynchronizationContext()
                .Subscribe(OnLockState)
                .AddTo(_subscriptions);
            _subscriptions.Add(MatrixPluginEditor.SubscribeOnChanged(OnConfigChanged, invokeImmediately: false));
            MatrixPluginEditor.PluginProperty
                .WhereNotNull()
                .Subscribe(OnPlugin)
                .AddTo(_subscriptions);
        }

        private void Unbind()
        {
            _subscriptions.Clear();
            _clientsSubscription?.Dispose();
            _clientsSubscription = null;
            _workingExpiry?.Pause();
            _workingExpiry = null;
            _lockTick?.Pause();
            _lockTick = null;
            _chipViews.Clear();
            _portField = null;
        }

        private void OnConnectionState(FmpState state) => Refresh();

        private void OnServerStatus(McpServerStatus status) => Refresh();

        private void OnInstallError(string? error) => Refresh();

        private void OnServerNote(string? note) => Refresh();

        private void OnConfigChanged(MatrixPlugin.UnityConnectionConfig config) => Refresh();

        private void OnAgentActivity(Unit _) => Refresh();

        private void OnLockState(EditorLockState? state) => RefreshDetails();

        private void OnPlugin(IToolHost plugin)
        {
            _clientsSubscription?.Dispose();
            _clientsSubscription = plugin.McpManager.OnClientsChanged
                .ObserveOnCurrentSynchronizationContext()
                .Subscribe(OnClients);
            OnClients(plugin.McpManager.ActiveClients);
        }

        private void OnClients(IEnumerable<McpClientData> clients)
        {
            _clients.Clear();
            _clients.AddRange(clients.Where(c => c.IsConnected));
            Refresh();
        }

        private BridgePhase ResolvePhase()
        {
            var connection = MatrixPluginEditor.ConnectionState.CurrentValue;
            return BridgeStatus.Resolve(
                MatrixActivation.IsEnabled && McpServerManager.PendingNote.CurrentValue != null,
                connection == FmpState.Connected,
                connection == FmpState.Connecting || connection == FmpState.Reconnecting,
                McpServerManager.ServerStatus.CurrentValue,
                CurrentFault,
                AgentActivity.IsAgentPlay,
                AgentActivity.IsWorking);
        }

        #region Status

        private void Refresh()
        {
            if (_status == null || _state == null)
                return;

            var phase = _previewActive ? _previewPhase : ResolvePhase();
            var fault = _previewActive ? _previewFault : CurrentFault;
            _phase = phase;

            _state.text = Word(phase);
            var phaseClass = _phaseClasses[(int)phase];
            foreach (var stateClass in _phaseClasses)
                _status.EnableInClassList(stateClass, stateClass == phaseClass);
            _toggle?.EnableInClassList("mb-toggle--on", phase != BridgePhase.Offline);
            if (_toggle != null)
                _toggle.tooltip = phase switch
                {
                    BridgePhase.Offline => "Bật kết nối MCP",
                    BridgePhase.Fault => "Thử chạy lại server",
                    _ => "Tắt kết nối MCP",
                };

            if (_note != null)
                _note.text = NoteFor(phase, fault);

            if (phase == BridgePhase.Working && !_previewActive)
                ScheduleWorkingExpiry();

            RefreshDetails();
        }

        private static string Word(BridgePhase phase) => phase switch
        {
            BridgePhase.Offline => "OFFLINE",
            BridgePhase.Linking => "ĐANG NỐI",
            BridgePhase.Online => "ONLINE",
            BridgePhase.Working => "ĐANG CHẠY",
            BridgePhase.PlayTesting => "PLAYTEST",
            BridgePhase.Fault => "LỖI",
            _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
        };

        private string NoteFor(BridgePhase phase, string? fault) => phase switch
        {
            BridgePhase.Fault => FirstLine(fault),
            BridgePhase.Working => FirstLine("> " + (_previewActive ? "preview" : AgentActivity.LastWriteTool)),
            BridgePhase.PlayTesting => "agent đang chơi thử game",
            BridgePhase.Linking => _previewActive ? string.Empty : FirstLine(LinkingNote()),
            BridgePhase.Offline => "bật để agent điều khiển Editor",
            _ => _previewActive ? string.Empty : FirstLine(McpServerManager.PortMoveNote.CurrentValue ?? "chờ lệnh"),
        };

        private static string? CurrentFault
            => McpServerManager.LastInstallError.CurrentValue ?? McpServerManager.ServerFault.CurrentValue;

        private static string LinkingNote()
        {
            var pending = McpServerManager.PendingNote.CurrentValue;
            if (!string.IsNullOrEmpty(pending))
                return pending!;
            return McpServerManager.ServerStatus.CurrentValue switch
            {
                McpServerStatus.Installing => "đang cài server",
                McpServerStatus.Starting => "đang khởi động server",
                _ => $"chờ server ở cổng {MatrixPluginEditor.Port}",
            };
        }

        private void ScheduleWorkingExpiry()
        {
            if (_state == null)
                return;
            _workingExpiry?.Pause();
            var delayMs = (long)(AgentActivity.WorkingSecondsLeft * 1000) + 50;
            _workingExpiry = _state.schedule.Execute(Refresh).StartingIn(delayMs);
        }

        private static string FirstLine(string? text)
        {
            if (text == null || text.Length == 0)
                return string.Empty;
            var end = text.IndexOfAny(new[] { '\r', '\n' });
            var line = end >= 0 ? text.Substring(0, end) : text;
            return line.Length > MaxNoteLength ? line.Substring(0, MaxNoteLength) + "..." : line;
        }

        private void OnToggleClicked(ClickEvent evt)
        {
            switch (_phase)
            {
                case BridgePhase.Offline:
                    MatrixActivation.Enable();
                    break;
                case BridgePhase.Linking:
                case BridgePhase.Online:
                case BridgePhase.Working:
                case BridgePhase.PlayTesting:
                    MatrixActivation.Disable();
                    break;
                case BridgePhase.Fault:
                    Retry();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(_phase), _phase, null);
            }
        }

        private static async void Retry()
        {
            try
            {
                McpServerManager.ResetFault();
                if (await McpServerManager.InstallServerBinaryIfNeeded())
                    MatrixActivation.Enable();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        #endregion

        #region Details

        private void RefreshDetails()
        {
            var state = _previewActive ? null : BridgeLock.State.CurrentValue;
            RefreshInfo(state);
            RefreshAgents(state);

            // ages in the info and agent rows move every second while someone holds the editor or waits for it
            var ticking = state != null && (state.Held || state.Waiting.Length > 0);
            if (!ticking)
                _lockTick?.Pause();
            else if (_lockTick == null && _status != null)
                _lockTick = _status.schedule.Execute(RefreshDetails).Every(1000);
            else
                _lockTick?.Resume();
        }

        private void RefreshInfo(EditorLockState? state)
        {
            // rebuilding would drop the port field and its focus
            if (_info == null || _portField != null)
                return;
            _info.Clear();

            var host = MatrixPluginEditor.Host.Replace("https://", string.Empty).Replace("http://", string.Empty).TrimEnd('/');
            var fault = _previewActive ? _previewFault : CurrentFault;
            var server = AddLine("Server", host, _phase == BridgePhase.Fault ? "err" : null);
            if (_phase == BridgePhase.Offline)
                AddLink(server, "đổi cổng", BeginPortEdit);
            else if (_phase == BridgePhase.Fault)
                AddLink(server, "cài lại", ReinstallServer);
            else
                AddLink(server, "copy", CopyEndpointNotify);

            if (_phase == BridgePhase.Fault)
            {
                AddLine("Lỗi", FirstLine(fault), "err");
                var log = AddLine("Log", "log server", "dim");
                AddLink(log, "mở", MenuItems.OpenServerLogs);
            }

            if (_phase != BridgePhase.Offline && _phase != BridgePhase.Fault)
            {
                if (state == null || !state.Held)
                {
                    AddLine("Editor", "rảnh", "ok");
                }
                else
                {
                    var line = AddLine("Editor", $"{Format(Age(state.AcquiredUnixMs))} · {Owner(state.Owner)}", "busy");
                    line.tooltip = BridgeLock.Tooltip(state);
                    AddLink(line, "giải phóng", () => BridgeLock.ShowMenu(line.worldBound));
                }
                if (state != null && state.Waiting.Length > 0)
                {
                    var queue = AddLine("Chờ", $"{state.Waiting.Length} agent", null);
                    AddLink(queue, "hàng chờ", () => BridgeLock.ShowMenu(queue.worldBound));
                }
            }

            AddLine("Token", MatrixPluginEditor.AuthOption == AuthOption.required ? "bắt buộc" : "tắt",
                MatrixPluginEditor.AuthOption == AuthOption.required ? "ok" : "err");

            var tools = AddLine("Tool", ToolCount(), null);
            AddLink(tools, "skills", MenuItems.ShowSkills);

            AddHyperLine();

            _version ??= UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(MatrixBridgeWindow).Assembly)?.version ?? "?";
            AddLine("Bản", "v" + _version, "dim");
        }

        private VisualElement AddLine(string key, string value, string? tone)
        {
            var line = new VisualElement();
            line.AddToClassList("mb-line");
            var keyLabel = new Label(key);
            keyLabel.AddToClassList("mb-line__key");
            var valueLabel = new Label(value) { name = "mb-line-value", tooltip = value };
            valueLabel.AddToClassList("mb-line__value");
            if (tone != null)
                valueLabel.AddToClassList("mb-line__value--" + tone);
            line.Add(keyLabel);
            line.Add(valueLabel);
            _info?.Add(line);
            return line;
        }

        // turning on goes through the Hyper Testing window, where only a person can confirm it
        private void AddHyperLine()
        {
            if (!HyperTesting.HyperTestingActivation.IsSupportedPlatform)
            {
                AddLine("Hyper", "chỉ Windows", "dim");
                return;
            }
            var on = HyperTesting.HyperTestingActivation.IsEnabled;
            var line = AddLine("Hyper", on ? "bật" : "tắt", on ? "ok" : "dim");
            line.tooltip = "Hyper Testing: chạy nhiều Editor clone để test song song (thử nghiệm, tốn RAM)";
            var toggle = new VisualElement();
            toggle.AddToClassList("mb-toggle");
            toggle.AddToClassList("mb-toggle--mini");
            toggle.EnableInClassList("mb-toggle--on", on);
            var knob = new VisualElement { pickingMode = PickingMode.Ignore };
            knob.AddToClassList("mb-toggle__knob");
            toggle.Add(knob);
            toggle.tooltip = on ? "Tắt Hyper Testing" : "Mở cửa sổ Hyper Testing để bật (cần gõ xác nhận)";
            toggle.RegisterCallback<ClickEvent>(_ =>
            {
                if (HyperTesting.HyperTestingActivation.IsEnabled)
                {
                    HyperTesting.HyperTestingActivation.Disable();
                    RefreshDetails();
                }
                else
                {
                    MenuItems.ShowHyperTesting();
                }
            });
            line.Add(toggle);
            AddLink(line, "mở", MenuItems.ShowHyperTesting);
        }

        private static void AddLink(VisualElement line, string text, Action onClick)
        {
            var link = new Label(text);
            link.AddToClassList("mb-link");
            link.RegisterCallback<ClickEvent>(_ => onClick());
            line.Add(link);
        }

        private static string ToolCount()
        {
            try
            {
                var manager = MatrixPluginEditor.Instance.Tools;
                var all = manager?.GetAllTools();
                if (manager == null || all == null)
                    return "-";
                var list = all.Where(tool => tool?.Name != null).ToList();
                return $"{list.Count(tool => manager.IsToolEnabled(tool.Name))}/{list.Count} bật";
            }
            catch (Exception)
            {
                return "-";
            }
        }

        private void RefreshAgents(EditorLockState? state)
        {
            if (_agents == null)
                return;
            _agents.Clear();

            var rows = 0;
            var claimed = new List<string>();
            if (state != null && state.Held)
            {
                var over = Age(state.AcquiredUnixMs) > LockCap;
                AddAgent(Owner(state.Owner), "giữ Editor" + (state.Task.Length > 0 ? " · " + state.Task : string.Empty), null,
                    over ? "mb-agent--holder mb-agent--over" : "mb-agent--holder", BridgeLock.Tooltip(state));
                claimed.Add(state.SessionId);
                claimed.Add(state.ClientName);
                rows++;
            }
            if (state != null)
            {
                foreach (var waiter in state.Waiting)
                {
                    var task = waiter.Task.Length > 0 ? "chờ: " + waiter.Task : "đang chờ";
                    var row = AddAgent(Owner(waiter.Owner), Format(Age(waiter.WaitingSinceUnixMs)) + " " + task, null, "mb-agent--waiter", "Chuột phải: cho đi trước hoặc gỡ khỏi hàng chờ");
                    var captured = waiter;
                    row.RegisterCallback<ContextClickEvent>(_ => BridgeLock.ShowWaiterMenu(captured, row.worldBound));
                    claimed.Add(waiter.SessionId);
                    claimed.Add(waiter.ClientName);
                    rows++;
                }
            }

            var others = _previewActive ? Enumerable.Repeat<McpClientData?>(null, _previewClients) : _clients.Select(c => (McpClientData?)c);
            // several sessions of the same client read as one row with a count, not as identical cards
            var idle = others.Where(client => client == null || !Claim(claimed, client)).ToList();
            foreach (var same in idle.GroupBy(ClientName, StringComparer.OrdinalIgnoreCase))
            {
                var count = same.Count();
                var sessions = same.Select(client => client == null ? "agent" :
                    $"{ClientName(client)} {client.ClientVersion} · {ShortSession(client.SessionId)}".Trim());
                AddAgent(same.Key, count > 1 ? $"{count} phiên đã kết nối" : "đã kết nối", count > 1 ? "×" + count : null, null,
                    string.Join("\n", sessions));
                rows++;
            }

            if (rows == 0)
            {
                var empty = new Label(_phase == BridgePhase.Offline ? "MCP đang tắt" : "Chưa có agent");
                empty.AddToClassList("mb-agents-empty");
                _agents.Add(empty);
            }
        }

        // a lock entry and a connected client are the same agent when the session or the client name matches
        private static bool Claim(List<string> claimed, McpClientData client)
        {
            var index = claimed.FindIndex(key => key.Length > 0 &&
                (key == client.SessionId || string.Equals(key, client.ClientName, StringComparison.OrdinalIgnoreCase)));
            if (index < 0)
                return false;
            claimed[index] = string.Empty;
            return true;
        }

        private VisualElement AddAgent(string name, string task, string? tag, string? classes, string? tooltip)
        {
            var row = new VisualElement();
            row.AddToClassList("mb-agent");
            if (classes != null)
                foreach (var cls in classes.Split(' '))
                    row.AddToClassList(cls);
            if (!string.IsNullOrEmpty(tooltip))
                row.tooltip = tooltip;

            var head = new VisualElement();
            head.AddToClassList("mb-agent__head");
            var dot = new VisualElement();
            dot.AddToClassList("mb-agent__dot");
            var nameLabel = new Label(name);
            nameLabel.AddToClassList("mb-agent__name");
            head.Add(dot);
            head.Add(nameLabel);
            if (tag != null)
            {
                var tagLabel = new Label(tag);
                tagLabel.AddToClassList("mb-agent__tag");
                head.Add(tagLabel);
            }

            var taskLabel = new Label(task);
            taskLabel.AddToClassList("mb-agent__task");
            if (string.IsNullOrEmpty(tooltip))
                row.tooltip = name + "\n" + task;
            row.Add(head);
            row.Add(taskLabel);
            _agents?.Add(row);
            return row;
        }

        private static string Owner(string owner) => owner.Length > 0 ? owner : "agent";

        private static string ClientName(McpClientData? client) => client == null ? "agent"
            : !string.IsNullOrEmpty(client.ClientTitle) ? client.ClientTitle!
            : !string.IsNullOrEmpty(client.ClientName) ? client.ClientName! : "agent";

        private static string ShortSession(string? session) => string.IsNullOrEmpty(session) ? "-" : session!.Length > 8 ? session.Substring(0, 8) : session;

        private static TimeSpan Age(long unixMs)
        {
            var age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
            return age < TimeSpan.Zero ? TimeSpan.Zero : age;
        }

        private static string Format(TimeSpan span)
            => span.TotalHours >= 1 ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}" : $"{span.Minutes}:{span.Seconds:00}";

        #endregion

        #region Agent chips

        private void BuildChips()
        {
            if (_chips == null)
                return;

            _chips.Clear();
            _chipViews.Clear();

            var template = EditorAssetLoader.LoadAssetAtPath<VisualTreeAsset>(_chipUxmlPaths, Logger);
            if (template == null)
            {
                Logger.LogError("{method} BridgeChip.uxml could not be loaded.", nameof(BuildChips));
                return;
            }

            foreach (var agent in BridgeAgents.Chips())
            {
                var chip = CreateChip(template, BridgeAgents.ShortName(agent));
                if (chip == null)
                    continue;
                chip.userData = agent;
                chip.RegisterCallback<ClickEvent>(OnChipClicked);
                chip.RegisterCallback<ContextClickEvent>(OnChipContextClicked);
                _chips.Add(chip);
                _chipViews.Add(chip);
            }

            var overflow = BridgeAgents.Overflow().Count;
            if (overflow > 0)
            {
                var more = CreateChip(template, $"+{overflow}");
                if (more != null)
                {
                    more.AddToClassList("mb-chip--more");
                    more.RegisterCallback<ClickEvent>(OnMoreClicked);
                    _chips.Add(more);
                }
            }

            RefreshChips();
        }

        private VisualElement? CreateChip(VisualTreeAsset template, string text)
        {
            var chip = template.Instantiate().Q<VisualElement>(className: "mb-chip");
            var label = chip?.Q<Label>("mb-chip-text");
            if (chip == null || label == null)
            {
                Logger.LogError("{method} BridgeChip.uxml is missing .mb-chip or #mb-chip-text.", nameof(CreateChip));
                return null;
            }
            label.text = text;
            return chip;
        }

        private void RefreshChips()
        {
            foreach (var chip in _chipViews)
            {
                if (chip.userData is not AgentConfig.AiAgentConfigurator agent)
                    continue;
                try
                {
                    var wiring = BridgeAgents.GetState(agent);
                    chip.EnableInClassList("mb-chip--wired", wiring == AgentWiring.Wired);
                    chip.EnableInClassList("mb-chip--stale", wiring == AgentWiring.Stale);
                    chip.tooltip = BridgeAgents.Describe(agent);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "{method} could not read the wiring state of '{agent}'.", nameof(RefreshChips), agent.AgentId);
                }
            }
        }

        private void OnChipClicked(ClickEvent evt)
        {
            if (evt.currentTarget is VisualElement chip && chip.userData is AgentConfig.AiAgentConfigurator agent)
                ToggleAgent(agent);
        }

        private void ToggleAgent(AgentConfig.AiAgentConfigurator agent)
        {
            try
            {
                BridgeAgents.Toggle(agent);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "{method} could not toggle '{agent}'.", nameof(ToggleAgent), agent.AgentId);
            }
            RefreshChips();
        }

        private void OnChipContextClicked(ContextClickEvent evt)
        {
            if (evt.currentTarget is not VisualElement chip || chip.userData is not AgentConfig.AiAgentConfigurator agent)
                return;
            var menu = new GenericMenu();
            AddCopyConfigItem(menu, "Copy cấu hình JSON", agent);
            menu.DropDown(chip.worldBound);
        }

        private void AddCopyConfigItem(GenericMenu menu, string path, AgentConfig.AiAgentConfigurator agent)
        {
            var text = string.Empty;
            try { text = BridgeAgents.GetConfigText(agent); }
            catch (Exception ex) { Logger.LogError(ex, "{method} could not build the config of '{agent}'.", nameof(AddCopyConfigItem), agent.AgentId); }
            if (string.IsNullOrEmpty(text))
                menu.AddDisabledItem(new GUIContent(path));
            else
                menu.AddItem(new GUIContent(path), false, CopyAgentConfig, agent);
        }

        private void CopyAgentConfig(object agent)
        {
            if (agent is not AgentConfig.AiAgentConfigurator configurator)
                return;
            try
            {
                var text = BridgeAgents.GetConfigText(configurator);
                if (string.IsNullOrEmpty(text))
                {
                    ShowNotification(new GUIContent($"{configurator.AgentName} không có file cấu hình MCP (chỉ dùng skill)"));
                    return;
                }
                GUIUtility.systemCopyBuffer = text;
                ShowNotification(new GUIContent($"Đã copy cấu hình {configurator.AgentName}"));
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "{method} could not build the config of '{agent}'.", nameof(CopyAgentConfig), configurator.AgentId);
            }
        }

        private void ToggleAgentFromMenu(object agent)
        {
            if (agent is AgentConfig.AiAgentConfigurator configurator)
                ToggleAgent(configurator);
        }

        private void OnMoreClicked(ClickEvent evt)
        {
            if (evt.currentTarget is not VisualElement chip)
                return;

            var menu = new GenericMenu();
            foreach (var agent in BridgeAgents.Overflow())
            {
                var wired = false;
                try { wired = BridgeAgents.GetState(agent) == AgentWiring.Wired; }
                catch (Exception ex) { Logger.LogError(ex, "{method} could not read '{agent}'.", nameof(OnMoreClicked), agent.AgentId); }
                menu.AddItem(new GUIContent(agent.AgentName), wired, ToggleAgentFromMenu, agent);
            }
            menu.AddSeparator(string.Empty);
            foreach (var agent in BridgeAgents.Overflow())
                AddCopyConfigItem(menu, "Copy cấu hình JSON/" + agent.AgentName, agent);
            menu.DropDown(chip.worldBound);
        }

        #endregion

        #region Menu

        private void OnMenuClicked(ClickEvent evt)
        {
            if (_menu == null)
                return;

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Copy địa chỉ"), false, CopyEndpointNotify);
            if (_phase == BridgePhase.Offline)
                menu.AddItem(new GUIContent("Đổi cổng"), false, BeginPortEdit);
            else
                menu.AddDisabledItem(new GUIContent("Đổi cổng (tắt MCP trước)"));
            foreach (var level in _menuLogLevels)
                menu.AddItem(new GUIContent("Mức log/" + level), MatrixPluginEditor.LogLevel == level, SetLogLevel, level);
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Skills"), false, MenuItems.ShowSkills);
            menu.AddItem(new GUIContent("Hyper Testing"), false, MenuItems.ShowHyperTesting);
            menu.AddItem(new GUIContent("VFX Studio"), false, MenuItems.ShowVfxStudio);
            menu.AddItem(new GUIContent("Mở thư mục log"), false, MenuItems.OpenServerLogs);
            menu.AddItem(new GUIContent("Mở file cấu hình"), false, RevealConfigFile);
            menu.AddItem(new GUIContent("Cài lại server"), false, ReinstallServer);
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Kiểm tra cập nhật"), false, () => EditorApplication.ExecuteMenuItem(MenuItems.Root + "Update Check/Check Now"));
            menu.AddItem(new GUIContent("Hướng dẫn"), false, () => EditorApplication.ExecuteMenuItem(MenuItems.Root + "Getting Started"));
            menu.DropDown(_menu.worldBound);
        }

        private void CopyEndpointNotify()
        {
            GUIUtility.systemCopyBuffer = McpServerManager.GetMcpEndpointUrl(MatrixPluginEditor.Host);
            ShowNotification(new GUIContent("Đã copy địa chỉ"));
        }

        private static void SetLogLevel(object level)
        {
            if (level is not LogLevel value)
                return;
            MatrixPluginEditor.LogLevel = value;
            MatrixPluginEditor.Instance.Save();
        }

        private static void RevealConfigFile() => EditorUtility.RevealInFinder(MatrixPluginEditor.AssetsFileAbsolutePath);

        private static void ReinstallServer() => _ = McpServerManager.InstallServerBinaryIfNeeded(force: true);

        #endregion

        #region Port

        private void BeginPortEdit()
        {
            if (_phase != BridgePhase.Offline || _info == null || _portField != null)
                return;
            var value = _info.Q<Label>("mb-line-value");
            if (value?.parent == null)
                return;

            var field = new TextField { value = MatrixPluginEditor.Port.ToString() };
            field.AddToClassList("mb-port");
            field.RegisterCallback<KeyDownEvent>(OnPortKey);
            field.RegisterCallback<FocusOutEvent>(OnPortFocusOut);
            value.parent.Insert(value.parent.IndexOf(value), field);
            value.style.display = DisplayStyle.None;
            _portField = field;
            field.Focus();
            field.SelectAll();
        }

        private void OnPortKey(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                CommitPort();
                evt.StopPropagation();
            }
            else if (evt.keyCode == KeyCode.Escape)
            {
                EndPortEdit();
                evt.StopPropagation();
            }
        }

        private void OnPortFocusOut(FocusOutEvent evt) => EndPortEdit();

        private void CommitPort()
        {
            var text = _portField?.value;
            EndPortEdit();
            if (!int.TryParse(text, out var port) || port < MinPort || port > MaxPort)
            {
                Logger.LogWarning("{method} port must be a number from {min} to {max}.", nameof(CommitPort), MinPort, MaxPort);
                return;
            }
            if (port == MatrixPluginEditor.Port)
                return;

            McpServerManager.StopServer();
            MatrixPluginEditor.LocalHost = $"http://localhost:{port}";
            MatrixPluginEditor.Instance.Save();
            if (MatrixPluginEditor.Instance.HasToolHostInstance)
            {
                MatrixPluginEditor.Instance.DisposeToolHostInstance();
                MatrixPluginEditor.Instance.BuildToolHostIfNeeded();
            }
            Refresh();
            RefreshChips();
        }

        private void EndPortEdit()
        {
            var field = _portField;
            if (field == null)
                return;
            _portField = null;
            field.UnregisterCallback<KeyDownEvent>(OnPortKey);
            field.UnregisterCallback<FocusOutEvent>(OnPortFocusOut);
            field.RemoveFromHierarchy();
            RefreshDetails();
        }

        #endregion
    }
}
