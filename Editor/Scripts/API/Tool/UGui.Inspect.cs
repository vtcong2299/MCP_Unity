#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;
using Feeder.ToolHost;
using Feeder.Reflect.Utils;
using UnityEditor.SceneManagement;
using UnityEngine;
using Component = UnityEngine.Component;
using UnityEngine.SceneManagement;
#if MATRIX_UGUI
using UnityEngine.UI;
#endif

namespace Feeder.MCP.Editor.API
{
    [AiToolType]
    public partial class Tool_UGui
    {
        public const string UGuiInspectToolId = "ugui-inspect";
        const int UGuiHardLineLimit = 3000;
        const float UGuiTolerance = 1f;

        [AiTool
        (
            UGuiInspectToolId,
            Title = "UI / uGUI Inspect",
            ReadOnlyHint = true,
            Enabled = false
        )]
        [AiSkillDescription("Dump the uGUI (Canvas) hierarchy of the open scenes or prefab stage as indented text, one " +
            "RectTransform per line with canvas-space rect, anchors, key UI components, text preview and layout-issue flags " +
            "(TEXT-OVERFLOW, OUT-OF-PARENT, OFF-SCREEN, BUTTON-COVERED, ...). Read-only, Edit and Play mode.")]
        [AiSkillBody("Reads every root Canvas of the open scenes and of the open prefab stage, or one subtree.\n\n" +
            "## Inputs\n\n" +
            "- `root` - scene path ('Canvas/Panel') or name of a Canvas or any RectTransform. Empty = every root Canvas.\n" +
            "- `onlyIssues` - only the lines that carry a flag, with their scene path.\n" +
            "- `maxDepth` (12), `maxLines` (300, max 3000), `includeInactive` (false).\n\n" +
            "## Output\n\n" +
            "`[indexPath] name (Components) rect=(x,y,w,h) anchors=min..max \"text\" !FLAGS` - rect is in root canvas units, " +
            "origin bottom-left, y up.\n\n" +
            "## Flags\n\n" +
            "- `TEXT-OVERFLOW` - Text or TextMeshPro content larger than its rect (clipped or spilling).\n" +
            "- `OUT-OF-PARENT` / `OFF-SCREEN` - rect beyond the parent or root canvas by more than 1px (not under Mask, RectMask2D or ScrollRect).\n" +
            "- `OUTSIDE-SAFE-AREA` - top-level child of a screen-space canvas outside Screen.safeArea.\n" +
            "- `STRETCH-MISMATCH` - point anchors but spans over 90% of the parent: will not adapt to other aspect ratios.\n" +
            "- `RAYCAST-BLOCKER` - transparent raycast target covering most of the canvas.\n" +
            "- `BUTTON-COVERED by <path>` - a raycast target drawn later covers the center of an interactable Button.\n" +
            "- `ZERO-SIZE`, `MISSING-SPRITE` (preserveAspect Image without sprite), `NEGATIVE-SCALE`, `NON-UNIT-SCALE` (layout group child).")]
        [Description("Dumps uGUI Canvas hierarchies as indented text: [indexPath] name (components) rect=(x,y,w,h canvas space) " +
            "anchors \"text\" plus issue flags (TEXT-OVERFLOW, OUT-OF-PARENT, OFF-SCREEN, OUTSIDE-SAFE-AREA, STRETCH-MISMATCH, " +
            "RAYCAST-BLOCKER, BUTTON-COVERED, ZERO-SIZE, MISSING-SPRITE, NEGATIVE-SCALE, NON-UNIT-SCALE). " +
            "Covers open scenes and the open prefab stage.")]
        public string Inspect
        (
            [Description("Scene path ('Canvas/Panel/Button') or name of a Canvas or RectTransform to start from. Empty = every root Canvas.")]
            string? root = null,
            [Description("When true, return only the lines with issue flags. Default false.")]
            bool onlyIssues = false,
            [Description("Maximum depth below the start. Default 12.")]
            int maxDepth = 12,
            [Description("Maximum output lines. Default 300, hard limit 3000.")]
            int maxLines = 300,
            [Description("When true, also lists inactive objects. Default false.")]
            bool includeInactive = false
        )
        {
#if MATRIX_UGUI
            return MainThread.Instance.Run(() => new UGuiScan(includeInactive).Run(root, onlyIssues, maxDepth, maxLines));
#else
            return "[Error] uGUI package (com.unity.ugui) is not installed.";
#endif
        }

#if MATRIX_UGUI
        sealed class UGuiScan
        {
            static Type? tmpType;
            static bool tmpSearched;

            readonly bool includeInactive;
            readonly Dictionary<Transform, int> order = new Dictionary<Transform, int>();
            readonly List<Graphic> targets = new List<Graphic>();
            readonly StringBuilder sb = new StringBuilder();
            int lines, limit;
            bool onlyIssues;

            public UGuiScan(bool includeInactive) => this.includeInactive = includeInactive;

            public string Run(string? rootQuery, bool onlyIssues, int maxDepth, int maxLines)
            {
                this.onlyIssues = onlyIssues;
                limit = Math.Max(1, Math.Min(maxLines, UGuiHardLineLimit));
                var canvases = RootCanvases();
                foreach (var canvas in canvases)
                    Index(canvas.transform);

                var starts = new List<RectTransform>();
                if (string.IsNullOrWhiteSpace(rootQuery))
                    starts.AddRange(canvases.Select(c => (RectTransform)c.transform));
                else
                {
                    var found = Find(rootQuery!.Trim());
                    if (found == null)
                        return $"[Error] No RectTransform '{rootQuery}' in the open scenes or prefab stage.";
                    starts.Add(found);
                }
                if (starts.Count == 0)
                    return "No root Canvas in the open scenes or prefab stage.";

                sb.AppendLine("Format: [indexPath] name (components) rect=(x,y,w,h) anchors=min..max \"text\" !ISSUES");
                sb.AppendLine("rect is in root canvas units, origin bottom-left, y up.");
                foreach (var start in starts)
                {
                    if (lines >= limit)
                        break;
                    var canvas = Outermost(start);
                    if (canvas == null)
                    {
                        sb.AppendLine($"[Error] '{Path(start)}' is not under a Canvas.");
                        continue;
                    }
                    var canvasRt = (RectTransform)canvas.transform;
                    sb.AppendLine();
                    sb.Append("Canvas '").Append(Path(canvasRt)).Append("' scene=").Append(canvas.gameObject.scene.name)
                        .Append(" mode=").Append(canvas.renderMode).Append(" size=").Append(Fmt(canvasRt.rect.width))
                        .Append('x').Append(Fmt(canvasRt.rect.height)).Append(" sortingOrder=").Append(canvas.sortingOrder).AppendLine();
                    Walk(start, canvas, "0", 0, maxDepth, Clipped(start));
                }
                if (lines >= limit)
                    sb.AppendLine($"... truncated at {limit} lines: narrow with 'root', lower 'maxDepth' or raise 'maxLines' (max {UGuiHardLineLimit}).");
                else if (onlyIssues && lines == 0)
                    sb.AppendLine("No issues.");
                return sb.ToString();
            }

            List<Canvas> RootCanvases()
            {
                var result = new List<Canvas>();
                foreach (var scene in Scenes())
                {
                    if (!scene.IsValid() || !scene.isLoaded)
                        continue;
                    foreach (var go in scene.GetRootGameObjects())
                        foreach (var canvas in go.GetComponentsInChildren<Canvas>(true))
                            if (IsRoot(canvas) && (includeInactive || canvas.gameObject.activeInHierarchy) && !result.Contains(canvas))
                                result.Add(canvas);
                }
                return result;
            }

            static IEnumerable<Scene> Scenes()
            {
                for (var i = 0; i < SceneManager.sceneCount; i++)
                    yield return SceneManager.GetSceneAt(i);
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null)
                    yield return stage.scene;
            }

            static bool IsRoot(Canvas canvas) =>
                canvas.transform.parent == null || canvas.transform.parent.GetComponentInParent<Canvas>(true) == null;

            static Canvas? Outermost(Transform t)
            {
                var all = t.GetComponentsInParent<Canvas>(true);
                return all.Length == 0 ? null : all[all.Length - 1];
            }

            RectTransform? Find(string query)
            {
                RectTransform? byName = null;
                foreach (var scene in Scenes())
                {
                    if (!scene.IsValid() || !scene.isLoaded)
                        continue;
                    foreach (var go in scene.GetRootGameObjects())
                        foreach (var rt in go.GetComponentsInChildren<RectTransform>(true))
                        {
                            if (Path(rt) == query)
                                return rt;
                            if (byName == null && rt.name == query)
                                byName = rt;
                        }
                }
                return byName;
            }

            void Index(Transform t)
            {
                if (!includeInactive && !t.gameObject.activeInHierarchy)
                    return;
                order[t] = order.Count;
                var graphic = t.GetComponent<Graphic>();
                if (graphic != null && graphic.enabled && graphic.raycastTarget && t.gameObject.activeInHierarchy && !RaycastsBlockedByGroup(t))
                    targets.Add(graphic);
                for (var i = 0; i < t.childCount; i++)
                    Index(t.GetChild(i));
            }

            static bool RaycastsBlockedByGroup(Transform t)
            {
                for (var p = t; p != null; p = p.parent)
                {
                    var group = p.GetComponent<CanvasGroup>();
                    if (group == null || !group.enabled)
                        continue;
                    if (!group.blocksRaycasts)
                        return true;
                    if (group.ignoreParentGroups)
                        return false;
                }
                return false;
            }

            static bool Clipped(Transform t)
            {
                for (var p = t.parent; p != null; p = p.parent)
                    if (Clips(p))
                        return true;
                return false;
            }

            static bool Clips(Transform t) =>
                t.GetComponent<Mask>() != null || t.GetComponent<RectMask2D>() != null || t.GetComponent<ScrollRect>() != null;

            void Walk(RectTransform rt, Canvas canvas, string index, int depth, int maxDepth, bool clipped)
            {
                if (lines >= limit)
                    return;
                if (!includeInactive && !rt.gameObject.activeInHierarchy)
                    return;
                var issues = Issues(rt, canvas, clipped);
                if (!onlyIssues || issues.Count > 0)
                {
                    if (onlyIssues)
                        sb.Append('[').Append(index).Append("] ").Append(Path(rt));
                    else
                        sb.Append(' ', depth * 2).Append('[').Append(index).Append("] ").Append(rt.name);
                    var components = Components(rt);
                    if (components.Length > 0)
                        sb.Append(" (").Append(components).Append(')');
                    if (!rt.gameObject.activeInHierarchy)
                        sb.Append(" inactive");
                    var r = CanvasRect(rt, canvas);
                    sb.Append(" rect=(").Append(Fmt(r.x)).Append(',').Append(Fmt(r.y)).Append(',').Append(Fmt(r.width)).Append(',').Append(Fmt(r.height)).Append(')');
                    sb.Append(" anchors=").Append(V(rt.anchorMin)).Append("..").Append(V(rt.anchorMax));
                    var text = TextOf(rt);
                    if (!string.IsNullOrEmpty(text))
                        sb.Append(" \"").Append(Preview(text!)).Append('"');
                    foreach (var issue in issues)
                        sb.Append(" !").Append(issue);
                    sb.AppendLine();
                    lines++;
                }
                if (depth >= maxDepth)
                    return;
                var childClipped = clipped || Clips(rt);
                for (var i = 0; i < rt.childCount; i++)
                    if (rt.GetChild(i) is RectTransform child)
                        Walk(child, canvas, index + "." + i, depth + 1, maxDepth, childClipped);
            }

            List<string> Issues(RectTransform rt, Canvas canvas, bool clipped)
            {
                var issues = new List<string>();
                var canvasRt = (RectTransform)canvas.transform;
                var rect = CanvasRect(rt, canvas);
                var canvasRect = new Rect(0, 0, canvasRt.rect.width, canvasRt.rect.height);
                var isCanvas = rt == canvasRt;
                var parent = rt.parent as RectTransform;

                TextOverflow(rt, issues);

                if (!isCanvas && !clipped && parent != null)
                {
                    if (parent == canvasRt)
                    {
                        var off = Outside(rect, canvasRect);
                        if (off != null)
                            issues.Add(Overlaps(rect, canvasRect) ? "OFF-SCREEN " + off : "OFF-SCREEN fully");
                    }
                    else
                    {
                        var parentRect = CanvasRect(parent, canvas);
                        var off = Outside(rect, parentRect);
                        if (off != null)
                            issues.Add("OUT-OF-PARENT " + off);
                        var offScreen = Outside(rect, canvasRect);
                        if (offScreen != null)
                            issues.Add(Overlaps(rect, canvasRect) ? "OFF-SCREEN " + offScreen : "OFF-SCREEN fully");
                    }
                }

                if (parent == canvasRt && canvas.renderMode != RenderMode.WorldSpace)
                    SafeArea(rect, canvasRect, issues);

                if (!isCanvas && parent != null && rt.anchorMin == rt.anchorMax && parent.GetComponent<LayoutGroup>() == null)
                {
                    var pw = parent.rect.width;
                    var ph = parent.rect.height;
                    var wr = pw > 0 ? rt.rect.width / pw : 0;
                    var hr = ph > 0 ? rt.rect.height / ph : 0;
                    if (wr > 0.9f || hr > 0.9f)
                        issues.Add($"STRETCH-MISMATCH point anchors span {Pct(wr)}% x {Pct(hr)}% of parent");
                }

                var graphic = rt.GetComponent<Graphic>();
                if (graphic != null && graphic.enabled && graphic.raycastTarget && graphic.color.a < 0.01f
                    && !(graphic is Text) && !IsTmp(graphic) && canvasRect.width > 0 && canvasRect.height > 0)
                {
                    var cover = Area(Intersect(rect, canvasRect)) / Area(canvasRect);
                    if (cover > 0.9f)
                        issues.Add($"RAYCAST-BLOCKER transparent covers {Pct(cover)}% of canvas");
                }

                var button = rt.GetComponent<Button>();
                if (button != null && button.IsInteractable() && button.isActiveAndEnabled)
                {
                    var by = CoveredBy(rt, canvas);
                    if (by != null)
                        issues.Add("BUTTON-COVERED by " + by);
                }

                if ((rt.rect.width <= 0 || rt.rect.height <= 0) && (graphic != null || rt.GetComponent<Selectable>() != null))
                    issues.Add($"ZERO-SIZE {Fmt(rt.rect.width)}x{Fmt(rt.rect.height)}");

                var image = graphic as Image;
                if (image != null && image.sprite == null && image.preserveAspect)
                    issues.Add("MISSING-SPRITE");

                var s = rt.localScale;
                if (s.x < 0 || s.y < 0 || s.z < 0)
                    issues.Add($"NEGATIVE-SCALE {V3(s)}");
                else if (parent != null && parent.GetComponent<LayoutGroup>() != null && (s - Vector3.one).sqrMagnitude > 1e-6f)
                {
                    var element = rt.GetComponent<LayoutElement>();
                    if (element == null || !element.ignoreLayout)
                        issues.Add($"NON-UNIT-SCALE {V3(s)} in layout group");
                }
                return issues;
            }

            static void TextOverflow(RectTransform rt, List<string> issues)
            {
                var w = rt.rect.width;
                var h = rt.rect.height;
                var text = rt.GetComponent<Text>();
                if (text != null && text.enabled && !text.resizeTextForBestFit && !string.IsNullOrEmpty(text.text))
                {
                    var pw = text.preferredWidth;
                    var ph = text.preferredHeight;
                    if (text.horizontalOverflow == HorizontalWrapMode.Overflow && pw > w + UGuiTolerance)
                        issues.Add($"TEXT-OVERFLOW-X pref={Fmt(pw)} > w={Fmt(w)}");
                    if (ph > h + UGuiTolerance)
                        issues.Add($"TEXT-OVERFLOW-Y pref={Fmt(ph)} > h={Fmt(h)}" + (text.verticalOverflow == VerticalWrapMode.Truncate ? " truncated" : " spills"));
                    return;
                }
                var tmp = Tmp(rt);
                if (tmp == null)
                    return;
                var overflowing = Get(tmp, "isTextOverflowing") as bool? ?? false;
                var tpw = Get(tmp, "preferredWidth") as float? ?? 0;
                var tph = Get(tmp, "preferredHeight") as float? ?? 0;
                if (overflowing)
                    issues.Add($"TEXT-OVERFLOW pref={Fmt(tpw)}x{Fmt(tph)} rect={Fmt(w)}x{Fmt(h)}");
            }

            static void SafeArea(Rect rect, Rect canvasRect, List<string> issues)
            {
                var safe = Screen.safeArea;
                float sw = Screen.width, sh = Screen.height;
                if (sw <= 0 || sh <= 0 || safe == new Rect(0, 0, sw, sh))
                    return;
                if (rect.width >= canvasRect.width * 0.98f && rect.height >= canvasRect.height * 0.98f)
                    return;
                var inCanvas = new Rect(safe.x / sw * canvasRect.width, safe.y / sh * canvasRect.height,
                    safe.width / sw * canvasRect.width, safe.height / sh * canvasRect.height);
                var off = Outside(rect, inCanvas);
                if (off != null)
                    issues.Add("OUTSIDE-SAFE-AREA " + off);
            }

            string? CoveredBy(RectTransform button, Canvas canvas)
            {
                if (!order.TryGetValue(button, out var buttonIndex))
                    return null;
                var world = button.TransformPoint(button.rect.center);
                var buttonKey = SortKey(button);
                foreach (var g in targets)
                {
                    var t = g.transform;
                    if (t == button || t.IsChildOf(button) || button.IsChildOf(t))
                        continue;
                    var gCanvas = Outermost(t);
                    if (gCanvas != canvas && !(gCanvas != null && gCanvas.renderMode == RenderMode.ScreenSpaceOverlay && canvas.renderMode == RenderMode.ScreenSpaceOverlay))
                        continue;
                    var key = SortKey(t);
                    var later = key.layer != buttonKey.layer ? key.layer > buttonKey.layer
                        : key.order != buttonKey.order ? key.order > buttonKey.order
                        : gCanvas == canvas && order[t] > buttonIndex;
                    if (!later)
                        continue;
                    var local = g.rectTransform.InverseTransformPoint(world);
                    if (g.rectTransform.rect.Contains(new Vector2(local.x, local.y)))
                        return Path(t);
                }
                return null;
            }

            static (int layer, int order) SortKey(Transform t)
            {
                Canvas? sorting = null;
                foreach (var c in t.GetComponentsInParent<Canvas>(true))
                {
                    sorting = c;
                    if (c.overrideSorting)
                        break;
                }
                return sorting == null ? (0, 0) : (SortingLayer.GetLayerValueFromID(sorting.sortingLayerID), sorting.sortingOrder);
            }

            static string Components(RectTransform rt)
            {
                var names = new List<string>();
                foreach (var c in rt.GetComponents<Component>())
                {
                    if (c == null || c is Transform)
                        continue;
                    var type = c.GetType();
                    var ns = type.Namespace ?? string.Empty;
                    if (c is Canvas || c is CanvasGroup || ns == "UnityEngine.UI" || ns == "TMPro")
                        names.Add(type.Name);
                }
                return string.Join(", ", names);
            }

            static string? TextOf(RectTransform rt)
            {
                var text = rt.GetComponent<Text>();
                if (text != null)
                    return text.text;
                var tmp = Tmp(rt);
                return tmp == null ? null : Get(tmp, "text") as string;
            }

            static Component? Tmp(Component c)
            {
                var type = TmpType();
                return type == null ? null : c.GetComponent(type);
            }

            static bool IsTmp(Component c)
            {
                var type = TmpType();
                return type != null && type.IsInstanceOfType(c);
            }

            static Type? TmpType()
            {
                if (tmpSearched)
                    return tmpType;
                tmpSearched = true;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    tmpType = assembly.GetType("TMPro.TMP_Text", false);
                    if (tmpType != null)
                        break;
                }
                return tmpType;
            }

            static object? Get(object target, string property)
            {
                try
                {
                    return target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance)?.GetValue(target);
                }
                catch (Exception)
                {
                    return null;
                }
            }

            static Rect CanvasRect(RectTransform rt, Canvas canvas)
            {
                var canvasRt = (RectTransform)canvas.transform;
                var corners = new Vector3[4];
                rt.GetWorldCorners(corners);
                var min = new Vector2(float.MaxValue, float.MaxValue);
                var max = new Vector2(float.MinValue, float.MinValue);
                foreach (var corner in corners)
                {
                    var p = (Vector2)canvasRt.InverseTransformPoint(corner);
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }
                var origin = canvasRt.rect.min;
                return Rect.MinMaxRect(min.x - origin.x, min.y - origin.y, max.x - origin.x, max.y - origin.y);
            }

            static string? Outside(Rect rect, Rect bounds)
            {
                var parts = new List<string>();
                if (bounds.xMin - rect.xMin > UGuiTolerance) parts.Add("left=" + Fmt(bounds.xMin - rect.xMin));
                if (rect.xMax - bounds.xMax > UGuiTolerance) parts.Add("right=" + Fmt(rect.xMax - bounds.xMax));
                if (rect.yMax - bounds.yMax > UGuiTolerance) parts.Add("top=" + Fmt(rect.yMax - bounds.yMax));
                if (bounds.yMin - rect.yMin > UGuiTolerance) parts.Add("bottom=" + Fmt(bounds.yMin - rect.yMin));
                return parts.Count == 0 ? null : string.Join(" ", parts);
            }

            static bool Overlaps(Rect a, Rect b) => Area(Intersect(a, b)) > 0;

            static Rect Intersect(Rect a, Rect b)
            {
                var xMin = Math.Max(a.xMin, b.xMin);
                var yMin = Math.Max(a.yMin, b.yMin);
                var xMax = Math.Min(a.xMax, b.xMax);
                var yMax = Math.Min(a.yMax, b.yMax);
                return xMax <= xMin || yMax <= yMin ? Rect.zero : Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            }

            static float Area(Rect r) => Math.Max(0, r.width) * Math.Max(0, r.height);

            static string Path(Transform t)
            {
                var names = new List<string>();
                for (var p = t; p != null; p = p.parent)
                    names.Add(p.name);
                names.Reverse();
                return string.Join("/", names);
            }

            static string Preview(string text)
            {
                var flat = text.Replace("\r", " ").Replace("\n", " ").Replace("\"", "'");
                return flat.Length <= 40 ? flat : flat.Substring(0, 40) + "...";
            }

            static string Pct(float ratio) => Mathf.RoundToInt(ratio * 100).ToString();
            static string Fmt(float v) => Math.Round(v, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            static string V(Vector2 v) => "(" + v.x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "," + v.y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + ")";
            static string V3(Vector3 v) => "(" + Fmt(v.x) + "," + Fmt(v.y) + "," + Fmt(v.z) + ")";
        }
#endif
    }
}
