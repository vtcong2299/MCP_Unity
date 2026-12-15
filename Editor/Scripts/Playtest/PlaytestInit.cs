#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Feeder.MCP.Editor.Playtest
{
    // writes a starter Playtest.md: the setup, the buttons found in the loaded scenes, and a smoke flow that clicks nothing
    internal static class PlaytestInit
    {
        const int MaxButtons = 80;

        public static string Write(string? file, bool overwrite)
        {
            var root = PlaytestRunner.ProjectRoot;
            var path = string.IsNullOrWhiteSpace(file)
                ? PlaytestFile.Find(root) ?? Path.Combine(root, "Docs", PlaytestFile.FileName)
                : Path.GetFullPath(Path.Combine(root, file!));
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (File.Exists(path) && !overwrite)
                throw new InvalidOperationException($"{relative} already exists: read it, or call action=list. overwrite=true replaces it.");

            var startScene = SceneManager.GetActiveScene().path;
            if (string.IsNullOrEmpty(startScene))
                startScene = EditorBuildSettings.scenes.FirstOrDefault(s => s.enabled)?.path ?? string.Empty;
            var buttons = Buttons();
            var source = EditorApplication.isPlaying ? "play mode" : "edit mode (UI built at runtime is missing)";

            var md = new StringBuilder();
            md.AppendLine($"# Playtest - {PlayerSettings.productName}").AppendLine();
            md.AppendLine("Starter file written by `playtest action=init`. Replace the smoke flow with real flows (skill matrix-playmode, 1.2 and 1.3):");
            md.AppendLine("read each button's click handler first and leave out ads, purchases, spending and equipping.").AppendLine();
            md.AppendLine("## Setup");
            md.AppendLine($"start-scene: {startScene}");
            md.AppendLine("speed: 2");
            md.AppendLine("timeout: 5");
            md.AppendLine("cursor: on");
            md.AppendLine("autoshot: clicks");
            md.AppendLine("shot-settle: 2");
            md.AppendLine("fail-on-console-errors: true");
            md.AppendLine("protect-prefs: on").AppendLine();
            md.AppendLine("## Clear screen").AppendLine();
            md.AppendLine("## Flow: smoke");
            md.AppendLine("The start scene loads and runs without console errors.");
            md.AppendLine("- shot start").AppendLine();
            md.AppendLine($"## Buttons found ({buttons.Count}, {source}, {DateTime.Now:yyyy-MM-dd})").AppendLine();
            md.AppendLine("```text");
            foreach (var row in buttons.Take(MaxButtons))
                md.AppendLine(row);
            if (buttons.Count > MaxButtons)
                md.AppendLine($"... {buttons.Count - MaxButtons} more");
            md.AppendLine("```").AppendLine();
            md.AppendLine("## Changelog");
            md.AppendLine($"- {DateTime.Now:yyyy-MM-dd}: starter file from playtest action=init.");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, md.ToString());

            var ignore = Path.Combine(root, ".gitignore");
            var ignored = File.Exists(ignore) && File.ReadAllText(ignore).Contains("Playtest_Runs");
            var runs = (Path.GetDirectoryName(relative) ?? string.Empty).Replace('\\', '/') + "/Playtest_Runs/";
            return $"Wrote {relative}: start-scene {startScene} (the open scene), {buttons.Count} buttons from {source}, flow 'smoke' (one shot, no clicks). " +
                   "Next: write real flows from the button list, then action=run flow=smoke." +
                   (ignored ? string.Empty : $" Add {runs} to .gitignore.");
        }

        static List<string> Buttons()
        {
            var rows = new List<string>();
            foreach (var s in UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Selectable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var go = s.gameObject;
                if (EditorUtility.IsPersistent(go))
                    continue;
                var path = Segment(go.transform);
                for (var t = go.transform.parent; t != null; t = t.parent)
                    path = Segment(t) + "/" + path;
                rows.Add($"/{path} | \"{Label(go)}\" | {State(s)}");
            }
            rows.Sort(StringComparer.Ordinal);
            return rows;
        }

        static string State(UnityEngine.UI.Selectable s)
        {
            var go = s.gameObject;
            if (!go.activeInHierarchy)
                return "inactive";
            var alpha = 1f;
            for (var t = go.transform; t != null; t = t.parent)
            {
                var canvas = t.GetComponent<Canvas>();
                if (canvas != null && !canvas.enabled)
                    return "hidden: Canvas off on " + t.name;
                var group = t.GetComponent<CanvasGroup>();
                if (group != null && group.enabled && (alpha *= group.alpha) <= 0.001f)
                    return "hidden: alpha 0 on " + t.name;
            }
            return s.IsInteractable() ? "shown" : "shown, not interactable";
        }

        static string Segment(Transform t)
        {
            if (t.parent == null)
                return t.name;
            int same = 0, index = 0;
            foreach (Transform sibling in t.parent)
            {
                if (sibling.name != t.name)
                    continue;
                if (sibling == t)
                    index = same;
                same++;
            }
            return same > 1 ? $"{t.name}[{index}]" : t.name;
        }

        static string Label(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Component>(true))
            {
                var property = c == null || c is UnityEngine.UI.Selectable ? null : c.GetType().GetProperty("text");
                if (property != null && property.PropertyType == typeof(string))
                    return ((string)property.GetValue(c) ?? string.Empty).Replace('\n', ' ');
            }
            return string.Empty;
        }
    }
}
