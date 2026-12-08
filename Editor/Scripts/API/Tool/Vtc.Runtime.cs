#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Feeder.ToolHost;
using Feeder.Reflect.Utils;
using UnityEngine;
using Component = UnityEngine.Component;
using Object = UnityEngine.Object;

namespace Feeder.MCP.Editor.API
{
    [AiToolType]
    public partial class Tool_VtcRuntime
    {
        public const string VtcRuntimeToolId = "vtc-runtime";
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
        const int MaxRows = 200;
        const int ShortValue = 80;
        const int LongValue = 2000;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        const string UiPackage = "VTC_UI", UiPanelType = "Vtcong.Core.UIPanel", BaseUiType = "Vtcong.Core.BaseUI";
        const string FsmPackage = "VTC_FSM", FsmType = "Vtcong.FSM.FSM";
        const string PoolPackage = "VTC_FastPool", PoolType = "Vtcong.Pool.VtcFastPool";
        const string EventPackage = "VTC_Event", EventBusType = "Vtcong.EventManager.EventManager";
        const string SavePackage = "VTC_FastSave", SaveType = "Vtcong.Core.FastSaveData";

        static readonly (string Package, string Type, string Actions)[] Packages =
        {
            (UiPackage, UiPanelType, "ui, panel-open, panel-close"),
            (FsmPackage, FsmType, "fsm"),
            (PoolPackage, PoolType, "pool"),
            (EventPackage, EventBusType, "events"),
            (SavePackage, SaveType, "save, save-set"),
            ("VTC_Singleton", "Vtcong.Core.Singleton`1", "-"),
        };

        static readonly string[] Actions = { "detect", "ui", "fsm", "pool", "events", "save", "save-set", "panel-open", "panel-close" };
        static readonly Dictionary<Type, FieldInfo[]> FsmFieldCache = new Dictionary<Type, FieldInfo[]>();

        [AiTool
        (
            VtcRuntimeToolId,
            Title = "Game / VTC Runtime",
            Enabled = false,
            ReadOnlyHint = false
        )]
        [AiSkillDescription("Read the live state of the studio VTC packages (UI panels, FSMs, FastPool pools, Event bus listeners, FastSave entries), " +
            "set a FastSave key, and show or hide a UIPanel in Play mode. Packages are found by reflection; a missing one answers [not-installed].")]
        [AiSkillBody("Finds the VTC runtime packages by type name at runtime, so it works in projects that have any or none of them.\n\n" +
            "## Actions\n\n" +
            "- `detect` - which VTC packages are present and which actions they enable.\n" +
            "- `ui` - every UIPanel in the loaded scenes (inactive too): BaseUI script, active, visible, sorting layer:order, alpha, and the top shown panel. " +
            "VTC_UI keeps no panel stack; 'top' is the highest canvas sorting among shown panels.\n" +
            "- `panel-open` / `panel-close` - `name` is the panel GameObject name or its BaseUI script name. Play mode only; animated show/hide.\n" +
            "- `fsm` - every FSM held in a field of a scene component: owner, field, current and previous state id, all state ids. FSMs only exist in Play mode.\n" +
            "- `pool` - every FastPool pool: id, prefab, active, idle, capacity (0 = unlimited).\n" +
            "- `events` - EventManager listeners per event type, with target methods.\n" +
            "- `save` - FastSave keys with type and value (truncated); `key` prints one value in full.\n" +
            "- `save-set` - writes `value` to `key` (parsed as the key's current type; new keys: bool, int, float, else string) and saves the file. " +
            "Strings, numbers, bools and enums only. Editor-changing: the save file on disk changes.\n\n" +
            "All actions except save-set and panel-open/close change nothing.")]
        [Description("Live state of the VTC packages. Actions: detect, ui, fsm, pool, events, save, save-set, panel-open, panel-close. " +
            "save-set writes the FastSave file; panel-open/close need Play mode. A missing package answers [not-installed].")]
        public string Inspect
        (
            [Description("detect, ui, fsm, pool, events, save, save-set, panel-open or panel-close.")]
            string action,
            [Description("Panel GameObject or BaseUI script name, for panel-open / panel-close.")]
            string? name = null,
            [Description("FastSave key: save prints it in full, save-set writes it.")]
            string? key = null,
            [Description("save-set value, parsed as the key's current type (new keys: bool, int, float, else string).")]
            string? value = null
        )
        {
            var kind = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (!Actions.Contains(kind))
                throw new ArgumentException($"action must be one of: {string.Join(", ", Actions)}.");
            return MainThread.Instance.Run(() =>
            {
                switch (kind)
                {
                    case "detect": return Detect();
                    case "ui": return RequirePackage(UiPackage, UiPanelType, Ui);
                    case "panel-open": return RequirePackage(UiPackage, UiPanelType, t => Panel(t, name, true));
                    case "panel-close": return RequirePackage(UiPackage, UiPanelType, t => Panel(t, name, false));
                    case "fsm": return RequirePackage(FsmPackage, FsmType, Fsm);
                    case "pool": return RequirePackage(PoolPackage, PoolType, Pool);
                    case "events": return RequirePackage(EventPackage, EventBusType, Events);
                    case "save": return RequirePackage(SavePackage, SaveType, t => Save(t, key));
                    default: return RequirePackage(SavePackage, SaveType, t => SaveSet(t, key, value));
                }
            });
        }

        public static string RequirePackage(string package, string typeName, Func<Type, string> body)
        {
            var type = FindType(typeName);
            return type == null ? $"[not-installed] {package} is not in this project" : body(type);
        }

        static Type? FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, false);
                if (type != null)
                    return type;
            }
            return null;
        }

        static string Detect()
        {
            var sb = new StringBuilder("package | type | found | actions\n");
            foreach (var p in Packages)
            {
                var found = FindType(p.Type) != null;
                sb.Append(p.Package).Append(" | ").Append(p.Type).Append(" | ").Append(found ? "yes" : "no").Append(" | ").AppendLine(found ? p.Actions : "-");
            }
            sb.Append("mode: ").Append(Application.isPlaying ? "play" : "edit (fsm, pool and events are usually empty)");
            return sb.ToString();
        }

        #region UI

        static string Ui(Type panelType)
        {
            var scripts = Scripts();
            var rows = Find(panelType).OfType<Component>().Where(p => p != null).Select(p =>
            {
                var canvas = p.GetComponent<Canvas>();
                var visible = Get(p, "isVisible") is true;
                var shown = p.gameObject.activeInHierarchy && visible && canvas != null && canvas.enabled;
                return (Panel: p, Canvas: canvas, Visible: visible, Shown: shown);
            }).OrderByDescending(r => r.Shown).ThenByDescending(r => LayerValue(r.Canvas)).ThenByDescending(r => r.Canvas != null ? r.Canvas.sortingOrder : 0).ToList();
            if (rows.Count == 0)
                return "No UIPanel in the loaded scenes.";

            var top = rows.FirstOrDefault(r => r.Shown).Panel;
            var sb = new StringBuilder();
            sb.Append("panels: ").Append(rows.Count).Append(" | top: ").AppendLine(top != null ? top.gameObject.name : "-");
            var managers = rows.Select(r => Get(r.Panel, "UIManager")).OfType<Object>().Where(m => m != null).Distinct().ToList();
            foreach (var m in managers)
                sb.Append("manager: ").Append(m.name).Append(" (").Append(m.GetType().Name).Append(") backgrounds queued: ").AppendLine(Count(Get(m, "backgroundQueue")));
            sb.AppendLine("name | script | active | visible | layer:order | alpha");
            foreach (var r in rows.Take(MaxRows))
            {
                var group = r.Panel.GetComponent<CanvasGroup>();
                sb.Append(r.Panel.gameObject.name).Append(" | ")
                    .Append(scripts.TryGetValue(r.Panel, out var s) ? s : "-").Append(" | ")
                    .Append(r.Panel.gameObject.activeInHierarchy ? 1 : 0).Append(" | ")
                    .Append(r.Visible ? 1 : 0).Append(" | ")
                    .Append(r.Canvas != null ? r.Canvas.sortingLayerName + ":" + r.Canvas.sortingOrder + (r.Canvas.enabled ? "" : " (off)") : "-").Append(" | ")
                    .AppendLine(group != null ? group.alpha.ToString("0.##", Inv) : "-");
            }
            if (rows.Count > MaxRows)
                sb.Append("... ").Append(rows.Count - MaxRows).AppendLine(" more");
            return sb.ToString().TrimEnd();
        }

        static string Panel(Type panelType, string? name, bool open)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("name is required for panel-open / panel-close.");
            if (!Application.isPlaying)
                return "[edit-mode] panel-open / panel-close run only in Play mode. Enter Play mode first.";
            var wanted = name!.Trim();
            var scripts = Scripts();
            var hits = Find(panelType).OfType<Component>().Where(p => p != null &&
                (Same(p.gameObject.name, wanted) || (scripts.TryGetValue(p, out var s) && Same(s, wanted)))).ToList();
            if (hits.Count == 0)
                return $"No UIPanel named '{wanted}'. Use action ui to list them.";
            if (hits.Count > 1)
                return $"'{wanted}' matches {hits.Count} panels: {string.Join(", ", hits.Select(h => h.gameObject.name))}. Use a unique name.";
            var panel = hits[0];
            var method = panel.GetType().GetMethod(open ? "ShowUiElement" : "HideUiElement", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(bool) }, null)
                ?? throw new InvalidOperationException("UIPanel has no ShowUiElement(bool) / HideUiElement(bool); the VTC_UI version differs.");
            Call(() => method.Invoke(panel, new object[] { false }));
            return $"{(open ? "Show" : "Hide")} requested on '{panel.gameObject.name}' (animated). active: {panel.gameObject.activeInHierarchy}, visible: {Get(panel, "isVisible")}.";
        }

        static Dictionary<Object, string> Scripts()
        {
            var map = new Dictionary<Object, string>();
            var baseUi = FindType(BaseUiType);
            if (baseUi == null)
                return map;
            foreach (var ui in Find(baseUi))
                if (ui != null && Get(ui, "uiPanel") is Object panel && panel != null)
                    map[panel] = ui.GetType().Name;
            return map;
        }

        static int LayerValue(Canvas? canvas) => canvas == null ? int.MinValue : SortingLayer.GetLayerValueFromID(canvas.sortingLayerID);

        #endregion

        #region FSM

        static string Fsm(Type fsmType)
        {
            var sb = new StringBuilder("owner | field | fsm | current | previous | states\n");
            var count = 0;
            foreach (var o in Find(typeof(MonoBehaviour)))
            {
                if (!(o is MonoBehaviour owner) || owner == null)
                    continue;
                foreach (var field in FsmFields(owner.GetType(), fsmType))
                {
                    var fsm = field.GetValue(owner);
                    if (fsm == null || count++ >= MaxRows)
                        continue;
                    var states = Get(fsm, "stateMap") is IDictionary map
                        ? string.Join(",", map.Keys.Cast<object>().Select(k => Convert.ToString(k, Inv)))
                        : "?";
                    sb.Append(owner.gameObject.name).Append('/').Append(owner.GetType().Name).Append(" | ")
                        .Append(field.Name).Append(" | ")
                        .Append(Get(fsm, "Name") ?? "-").Append(" | ")
                        .Append(StateId(Get(fsm, "currentState"))).Append(" | ")
                        .Append(StateId(Get(fsm, "previousState"))).Append(" | ")
                        .AppendLine(states);
                }
            }
            if (count == 0)
                return "No FSM held by a component in the loaded scenes" + (Application.isPlaying ? "." : " (FSMs are built in Play mode).");
            if (count > MaxRows)
                sb.Append("... ").Append(count - MaxRows).AppendLine(" more");
            return sb.ToString().TrimEnd();
        }

        static FieldInfo[] FsmFields(Type type, Type fsmType)
        {
            if (FsmFieldCache.TryGetValue(type, out var cached))
                return cached;
            var fields = new List<FieldInfo>();
            for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                fields.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Where(f => fsmType.IsAssignableFrom(f.FieldType)));
            return FsmFieldCache[type] = fields.ToArray();
        }

        static string StateId(object? state) => state == null ? "-" : Convert.ToString(Get(state, "id"), Inv) ?? "?";

        #endregion

        #region Pool

        static string Pool(Type poolType)
        {
            if (!(GetStatic(poolType, "PoolsById") is IDictionary pools))
                return "VtcFastPool.PoolsById not found; the VTC_FastPool version differs.";
            if (pools.Count == 0)
                return "No pools" + (Application.isPlaying ? "." : " (pools are created in Play mode).");
            var sb = new StringBuilder("id | prefab | active | idle | capacity\n");
            foreach (var pool in pools.Values.Cast<object>().Take(MaxRows))
            {
                var capacity = Get(pool, "Capacity");
                sb.Append(Get(pool, "Id")).Append(" | ")
                    .Append(Get(pool, "Prefab") is Object prefab && prefab != null ? prefab.name : "(destroyed)").Append(" | ")
                    .Append(Alive(Get(pool, "Active"))).Append(" | ")
                    .Append(Alive(Get(pool, "Idle"))).Append(" | ")
                    .AppendLine(capacity is int c && c > 0 ? c.ToString(Inv) : "0");
            }
            if (pools.Count > MaxRows)
                sb.Append("... ").Append(pools.Count - MaxRows).AppendLine(" more");
            return sb.ToString().TrimEnd();
        }

        static int Alive(object? items) => items is IEnumerable e ? e.Cast<object>().Count(i => i is Object u && u != null) : 0;

        #endregion

        #region Events

        static string Events(Type busType)
        {
            var bus = GetStatic(busType, "instance");
            if (bus == null)
                return "EventManager not created yet: no listeners.";
            if (!(Get(bus, "listeners") is IDictionary map))
                return "EventManager.listeners not found; the VTC_Event version differs.";
            var rows = new List<(string Event, int Count, string Targets)>();
            foreach (DictionaryEntry entry in map)
            {
                var delegates = (entry.Value as IEnumerable)?.Cast<object?>().Where(l => l != null).Select(l => Get(l, "Source") as Delegate).Where(d => d != null).ToList() ?? new List<Delegate?>();
                var targets = delegates.Select(d => (d!.Method.DeclaringType?.Name ?? "?") + "." + d.Method.Name + (d.Target is Object u && u == null ? "(destroyed)" : "")).Distinct().ToList();
                var shown = string.Join(", ", targets.Take(5)) + (targets.Count > 5 ? $" +{targets.Count - 5}" : "");
                rows.Add(((entry.Key as Type)?.Name ?? Convert.ToString(entry.Key, Inv) ?? "?", delegates.Count, shown));
            }
            if (rows.Count == 0)
                return "No listeners.";
            var sb = new StringBuilder("event | listeners | targets\n");
            foreach (var r in rows.OrderByDescending(r => r.Count).Take(MaxRows))
                sb.Append(r.Event).Append(" | ").Append(r.Count).Append(" | ").AppendLine(r.Targets);
            return sb.ToString().TrimEnd();
        }

        #endregion

        #region Save

        static string Save(Type saveType, string? key)
        {
            if (!string.IsNullOrEmpty(key))
            {
                if (!(Invoke(saveType, "HasKey", new[] { typeof(string) }, key) is true))
                    return $"No FastSave key '{key}'.";
                var type = Invoke(saveType, "GetValueType", new[] { typeof(string) }, key) as Type;
                var value = type == null ? null : Invoke(saveType, "Get", new[] { typeof(string), typeof(Type) }, key, type);
                return $"{key} ({type?.Name ?? "null"}): {Show(value, LongValue)}";
            }
            var keys = (Invoke(saveType, "GetAllKeys", Type.EmptyTypes) as IEnumerable)?.Cast<string>().OrderBy(k => k, StringComparer.Ordinal).ToList() ?? new List<string>();
            var sb = new StringBuilder();
            sb.Append("file: ").Append(GetStatic(saveType, "FilePath")).Append(" | keys: ").Append(keys.Count)
                .Append(" | dirty: ").Append(GetStatic(saveType, "IsDirty")).Append(" | load: ").AppendLine(Convert.ToString(GetStatic(saveType, "LoadStatus"), Inv));
            if (keys.Count == 0)
                return sb.ToString().TrimEnd();
            sb.AppendLine("key | type | value");
            foreach (var k in keys.Take(MaxRows))
            {
                var type = Invoke(saveType, "GetValueType", new[] { typeof(string) }, k) as Type;
                var value = type == null ? null : Invoke(saveType, "Get", new[] { typeof(string), typeof(Type) }, k, type);
                sb.Append(k).Append(" | ").Append(type?.Name ?? "null").Append(" | ").AppendLine(Show(value, ShortValue));
            }
            if (keys.Count > MaxRows)
                sb.Append("... ").Append(keys.Count - MaxRows).AppendLine(" more");
            return sb.ToString().TrimEnd();
        }

        static string SaveSet(Type saveType, string? key, string? value)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("key is required for save-set.");
            if (value == null)
                throw new ArgumentException("value is required for save-set.");
            var type = Invoke(saveType, "GetValueType", new[] { typeof(string) }, key) as Type ?? Infer(value);
            var parsed = Parse(value, type);
            var set = saveType.GetMethods(PublicStatic).FirstOrDefault(m => m.Name == "Set" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2)
                ?? throw new InvalidOperationException("FastSaveData.Set<T>(string, T) not found; the VTC_FastSave version differs.");
            Call(() => set.MakeGenericMethod(type).Invoke(null, new[] { key, parsed }));
            Call(() => Invoke(saveType, "Save", new[] { typeof(bool) }, false));
            return $"Set '{key}' = {Show(parsed, ShortValue)} ({type.Name}); saved to {GetStatic(saveType, "FilePath")}.";
        }

        static Type Infer(string text)
        {
            var t = text.Trim();
            if (bool.TryParse(t, out _))
                return typeof(bool);
            if (int.TryParse(t, NumberStyles.Integer, Inv, out _))
                return typeof(int);
            if (float.TryParse(t, NumberStyles.Float, Inv, out _))
                return typeof(float);
            return typeof(string);
        }

        static object Parse(string text, Type type)
        {
            if (type == typeof(string))
                return text;
            try
            {
                if (type.IsEnum)
                    return Enum.Parse(type, text.Trim(), true);
                if (type == typeof(bool))
                    return bool.Parse(text.Trim());
                if (type.IsPrimitive || type == typeof(decimal))
                    return Convert.ChangeType(text.Trim(), type, Inv);
            }
            catch (Exception e) when (e is FormatException || e is OverflowException || e is ArgumentException)
            {
                throw new ArgumentException($"'{text}' is not a valid {type.Name}.");
            }
            throw new ArgumentException($"Key holds {type.Name}; save-set writes only strings, numbers, bools and enums. Use script-execute for other types.");
        }

        #endregion

        #region Reflection

        static Object[] Find(Type type) => Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None);

        static object? Get(object? target, string member)
        {
            if (target == null)
                return null;
            for (var t = target.GetType(); t != null; t = t.BaseType)
            {
                var field = t.GetField(member, Members);
                if (field != null)
                    return field.GetValue(field.IsStatic ? null : target);
                var property = t.GetProperty(member, Members);
                if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
                    return property.GetValue(property.GetGetMethod(true).IsStatic ? null : target);
            }
            return null;
        }

        static object? GetStatic(Type type, string member)
        {
            var field = type.GetField(member, Members);
            if (field != null && field.IsStatic)
                return field.GetValue(null);
            var property = type.GetProperty(member, Members);
            return property != null && property.CanRead && property.GetGetMethod(true).IsStatic ? property.GetValue(null) : null;
        }

        static object? Invoke(Type type, string method, Type[] signature, params object?[] args)
            => type.GetMethod(method, PublicStatic, null, signature, null)?.Invoke(null, args);

        static void Call(Action action)
        {
            try
            {
                action();
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                throw new InvalidOperationException(e.InnerException.Message, e.InnerException);
            }
        }

        static string Count(object? collection) => Get(collection, "Count") is int n ? n.ToString(Inv) : "-";

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        static string Show(object? value, int max)
        {
            string text;
            switch (value)
            {
                case null: text = "null"; break;
                case string s: text = "\"" + s + "\""; break;
                case bool b: text = b ? "true" : "false"; break;
                case IFormattable f: text = f.ToString(null, Inv); break;
                case IDictionary d:
                    // IEnumerable of a generic dictionary yields KeyValuePair; only IDictionary's own enumerator yields DictionaryEntry
                    var pairs = new List<string>();
                    var it = d.GetEnumerator();
                    while (pairs.Count < 10 && it.MoveNext())
                        pairs.Add(Show(it.Key, 40) + ": " + Show(it.Value, 40));
                    text = "{" + d.Count + "} " + string.Join(", ", pairs);
                    break;
                case IEnumerable e:
                    var items = e.Cast<object?>().ToList();
                    text = "[" + items.Count + "] " + string.Join(", ", items.Take(10).Select(i => Show(i, 40)));
                    break;
                default: text = Json(value); break;
            }
            text = text.Replace('\r', ' ').Replace('\n', ' ');
            return text.Length > max ? text.Substring(0, max) + "..." : text;
        }

        static string Json(object value)
        {
            try
            {
                var json = JsonUtility.ToJson(value);
                if (!string.IsNullOrEmpty(json) && json != "{}")
                    return json;
            }
            catch (ArgumentException)
            {
            }
            return value.ToString() ?? value.GetType().Name;
        }

        #endregion
    }
}
