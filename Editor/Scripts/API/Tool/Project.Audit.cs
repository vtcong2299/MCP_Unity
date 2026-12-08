#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Feeder.ToolHost;
using Feeder.Reflect.Utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Component = UnityEngine.Component;

namespace Feeder.MCP.Editor.API
{
    [AiToolType]
    public partial class Tool_ProjectAudit
    {
        public const string ProjectAuditToolId = "project-audit";
        const string AddressablesFolder = "Assets/AddressableAssetsData";
        static readonly Regex AddressableGuid = new Regex(@"m_GUID:\s*([0-9a-f]{32})", RegexOptions.Compiled);
        static readonly string[] CodeExtensions = { ".cs", ".asmdef", ".asmref", ".dll", ".rsp" };

        public sealed class AuditRow
        {
            public string Asset { get; set; } = string.Empty;
            public string? Object { get; set; }
            public string? Component { get; set; }
            public string? Property { get; set; }
            public string? Type { get; set; }
            public int? Count { get; set; }
        }

        public sealed class AuditResult
        {
            public string Action { get; set; } = string.Empty;
            public string Folder { get; set; } = string.Empty;
            public int Total { get; set; }
            public bool Truncated { get; set; }
            public string? Message { get; set; }
            public List<AuditRow> Rows { get; set; } = new List<AuditRow>();
        }

        [AiTool
        (
            ProjectAuditToolId,
            Title = "Assets / Project Audit",
            Enabled = false,
            ReadOnlyHint = true
        )]
        [AiSkillDescription("Read-only project audit: missing scripts, missing object references, who references an asset, and assets nothing uses.")]
        [AiSkillBody("Changes nothing. `folder` scopes the scan (default `Assets`), `limit` caps the rows (default 100); `Total` is the full count and `Truncated` says rows were cut.\n\n" +
            "## Actions\n\n" +
            "- `missing-scripts` - prefabs under `folder` and every open scene: asset, object path, count of missing MonoBehaviours on that object.\n" +
            "- `missing-refs` - object references that point to a deleted object, in prefabs, ScriptableObjects and open scenes: asset, object path, component, property path.\n" +
            "- `references-to` - assets under `folder` that directly depend on `asset` (path or guid). Slow on big folders: narrow `folder` when you can.\n" +
            "- `unused` - assets under `folder` not reached from enabled Build Settings scenes, Resources, StreamingAssets, Editor folders or Addressables entries. " +
            "Scripts and code files (.cs, .asmdef, .asmref, .dll, .rsp) are skipped entirely. Assets loaded by path or name at runtime look unused: check before deleting.\n\n" +
            "Open scenes count for `missing-scripts` and `missing-refs` whatever `folder` is.")]
        [Description("Read-only audit. Actions: missing-scripts, missing-refs, references-to (needs asset), unused. Returns rows plus Total and Truncated.")]
        public AuditResult Audit
        (
            [Description("missing-scripts, missing-refs, references-to or unused.")]
            string action,
            [Description("Asset path or guid for references-to.")]
            string? asset = null,
            [Description("Folder to scan. Default Assets.")]
            string? folder = null,
            [Description("Maximum rows returned. Default 100.")]
            int limit = 100
        )
        {
            var kind = (action ?? string.Empty).Trim().ToLowerInvariant();
            var scope = string.IsNullOrWhiteSpace(folder) ? "Assets" : folder!.Trim().Replace('\\', '/').TrimEnd('/');
            return MainThread.Instance.Run(() =>
            {
                if (!AssetDatabase.IsValidFolder(scope))
                    throw new ArgumentException($"'{scope}' is not a folder in the project.");
                var rows = new List<AuditRow>();
                string? message = null;
                switch (kind)
                {
                    case "missing-scripts":
                        MissingScripts(scope, rows);
                        break;
                    case "missing-refs":
                        MissingRefs(scope, rows);
                        break;
                    case "references-to":
                        message = ReferencesTo(scope, asset, rows);
                        break;
                    case "unused":
                        message = Unused(scope, rows);
                        break;
                    default:
                        throw new ArgumentException("action must be missing-scripts, missing-refs, references-to or unused.");
                }
                var max = Math.Max(0, limit);
                return new AuditResult
                {
                    Action = kind,
                    Folder = scope,
                    Total = rows.Count,
                    Truncated = rows.Count > max,
                    Message = message ?? (rows.Count == 0 ? "Nothing found." : null),
                    Rows = rows.Take(max).ToList(),
                };
            });
        }

        static IEnumerable<string> Paths(string filter, string scope)
            => AssetDatabase.FindAssets(filter, new[] { scope })
                .Select(g => AssetDatabase.GUIDToAssetPath(g))
                .Where(p => !string.IsNullOrEmpty(p) && !AssetDatabase.IsValidFolder(p))
                .Distinct();

        static IEnumerable<(string asset, GameObject root)> Roots(string scope)
        {
            foreach (var path in Paths("t:Prefab", scope))
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root != null)
                    yield return (path, root);
            }
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                    continue;
                var name = string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;
                foreach (var root in scene.GetRootGameObjects())
                    yield return (name, root);
            }
        }

        static string PathOf(Transform t)
        {
            var path = t.name;
            for (var p = t.parent; p != null; p = p.parent)
                path = p.name + "/" + path;
            return path;
        }

        static void MissingScripts(string scope, List<AuditRow> rows)
        {
            foreach (var (asset, root) in Roots(scope))
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    var count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                    if (count > 0)
                        rows.Add(new AuditRow { Asset = asset, Object = PathOf(t), Count = count });
                }
        }

        static void MissingRefs(string scope, List<AuditRow> rows)
        {
            foreach (var (asset, root) in Roots(scope))
                foreach (var c in root.GetComponentsInChildren<Component>(true))
                    if (c != null)
                        Scan(c, asset, PathOf(c.transform), rows);
            foreach (var path in Paths("t:ScriptableObject", scope))
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (o is ScriptableObject so)
                        Scan(so, path, so.name, rows);
        }

        static void Scan(UnityEngine.Object target, string asset, string objectPath, List<AuditRow> rows)
        {
            using var so = new SerializedObject(target);
            var it = so.GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue != null)
                    continue;
#if UNITY_6000_4_OR_NEWER
                var dangling = it.objectReferenceEntityIdValue.IsValid();
#else
                var dangling = it.objectReferenceInstanceIDValue != 0;
#endif
                if (dangling)
                    rows.Add(new AuditRow { Asset = asset, Object = objectPath, Component = target.GetType().Name, Property = it.propertyPath });
            }
        }

        static string ReferencesTo(string scope, string? asset, List<AuditRow> rows)
        {
            var key = (asset ?? string.Empty).Trim();
            if (key.Length == 0)
                throw new ArgumentException("asset (path or guid) is required for references-to.");
            var target = !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(key)) ? key : AssetDatabase.GUIDToAssetPath(key);
            if (string.IsNullOrEmpty(target) || AssetDatabase.LoadMainAssetAtPath(target) == null)
                throw new ArgumentException($"No asset at path or guid '{key}'.");
            foreach (var path in Paths(string.Empty, scope))
                if (path != target && AssetDatabase.GetDependencies(path, false).Contains(target))
                    rows.Add(new AuditRow { Asset = path, Type = AssetDatabase.GetMainAssetTypeAtPath(path)?.Name });
            return $"Direct dependents of '{target}'.";
        }

        static bool IsRootPath(string path)
            => path.Contains("/Resources/") || path.Contains("/Editor/") || path.StartsWith("Assets/StreamingAssets/")
               || path.StartsWith("Assets/Editor Default Resources/") || path.StartsWith(AddressablesFolder + "/");

        static string Unused(string scope, List<AuditRow> rows)
        {
            var roots = EditorBuildSettings.scenes.Where(s => s.enabled && !string.IsNullOrEmpty(s.path)).Select(s => s.path).ToList();
            var all = Paths(string.Empty, "Assets").ToList();
            roots.AddRange(all.Where(IsRootPath));
            var addressableFolders = new List<string>();
            if (AssetDatabase.IsValidFolder(AddressablesFolder))
                foreach (var path in Paths(string.Empty, AddressablesFolder).Where(p => p.EndsWith(".asset")))
                    foreach (Match m in AddressableGuid.Matches(File.ReadAllText(path)))
                    {
                        var entry = AssetDatabase.GUIDToAssetPath(m.Groups[1].Value);
                        if (string.IsNullOrEmpty(entry))
                            continue;
                        if (AssetDatabase.IsValidFolder(entry))
                            addressableFolders.Add(entry + "/");
                        else
                            roots.Add(entry);
                    }
            roots.AddRange(all.Where(p => addressableFolders.Any(f => p.StartsWith(f, StringComparison.Ordinal))));
            var reached = new HashSet<string>(AssetDatabase.GetDependencies(roots.Distinct().ToArray(), true));
            reached.UnionWith(roots);
            foreach (var path in Paths(string.Empty, scope))
            {
                if (reached.Contains(path) || IsRootPath(path) || addressableFolders.Any(f => path.StartsWith(f, StringComparison.Ordinal)))
                    continue;
                if (CodeExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                    continue;
                rows.Add(new AuditRow { Asset = path, Type = AssetDatabase.GetMainAssetTypeAtPath(path)?.Name });
            }
            return "Scripts and code files are skipped. Assets loaded by name or path at runtime may show as unused.";
        }
    }
}
