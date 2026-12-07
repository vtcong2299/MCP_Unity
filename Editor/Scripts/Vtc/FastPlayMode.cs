#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Feeder.MCP.Editor.UI;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Feeder.MCP.Editor.Vtc
{
    // vào Play không reload domain: bỏ được bước reload mỗi lần bấm Play, đổi lại biến static giữ giá trị của lần Play trước
    internal static class FastPlayMode
    {
        const string MenuPath = MenuItems.Root + "Fast Play Mode (no domain reload)";
        const int MenuPriority = 1000;
        const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static bool IsOn => EditorSettings.enterPlayModeOptionsEnabled
                                   && (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) != 0;

        public static void Set(bool on)
        {
            EditorSettings.enterPlayModeOptionsEnabled = on;
            EditorSettings.enterPlayModeOptions = on ? EnterPlayModeOptions.DisableDomainReload : EnterPlayModeOptions.None;
            AssetDatabase.SaveAssets();
        }

        // biến static ghi được của code game (Assets/) trong class không có hàm [RuntimeInitializeOnLoadMethod] để đặt lại
        public static List<string> Audit()
        {
            var projectAssemblies = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .Where(a => a.sourceFiles.Any(f => f.StartsWith("Assets/", StringComparison.Ordinal)))
                .Select(a => a.name));

            var found = new List<string>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!projectAssemblies.Contains(assembly.GetName().Name))
                    continue;
                foreach (var type in TypesOf(assembly))
                {
                    if (type.IsEnum || type.IsDefined(typeof(CompilerGeneratedAttribute), false))
                        continue;
                    if (type.GetMethods(StaticMembers).Any(m => m.IsDefined(typeof(RuntimeInitializeOnLoadMethodAttribute), false)))
                        continue;
                    foreach (var field in type.GetFields(StaticMembers))
                    {
                        if (field.IsLiteral || field.IsInitOnly)
                            continue;
                        var name = field.Name;
                        if (name.StartsWith("<", StringComparison.Ordinal))
                        {
                            if (!name.EndsWith(">k__BackingField", StringComparison.Ordinal))
                                continue;
                            name = name.Substring(1, name.IndexOf('>') - 1);
                        }
                        found.Add($"{type.FullName}.{name}");
                    }
                }
            }
            found.Sort(StringComparer.Ordinal);
            return found;
        }

        public static string Report(IReadOnlyList<string> risky, int maxResults)
        {
            var text = new StringBuilder();
            text.AppendLine($"Fast Play Mode: {(IsOn ? "ON (no domain reload)" : "OFF (domain reloads on Play)")}");
            if (risky.Count == 0)
            {
                text.AppendLine("No writable static field without a reset in project code (Assets/).");
                return text.ToString();
            }
            text.AppendLine($"{risky.Count} writable static field(s) in classes without a [RuntimeInitializeOnLoadMethod] reset. " +
                            "Without domain reload they keep their value from the previous Play:");
            foreach (var name in risky.Take(maxResults))
                text.AppendLine("- " + name);
            if (risky.Count > maxResults)
                text.AppendLine($"... and {risky.Count - maxResults} more");
            text.AppendLine("Reset each in a static method marked [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)], " +
                            "or make it readonly/const when it never changes.");
            return text.ToString();
        }

        static IEnumerable<Type> TypesOf(System.Reflection.Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.Where(t => t != null)!;
            }
        }

        [MenuItem(MenuPath, priority = MenuPriority)]
        static void Toggle()
        {
            if (IsOn)
            {
                Set(false);
                Debug.Log("[Unity MCP] Fast Play Mode: OFF. Unity reloads the domain on every Play again.");
                return;
            }

            var risky = Audit();
            if (risky.Count > 0)
            {
                Debug.LogWarning("[Unity MCP] " + Report(risky, int.MaxValue));
                if (!EditorUtility.DisplayDialog("Fast Play Mode",
                        $"Có {risky.Count} biến static trong code game chưa được đặt lại khi vào Play (danh sách ở Console).\n\n" +
                        "Không reload domain thì các biến này giữ giá trị của lần Play trước, game có thể chạy sai.",
                        "Vẫn bật", "Huỷ"))
                    return;
            }
            Set(true);
            Debug.Log("[Unity MCP] Fast Play Mode: ON. Play starts without a domain reload.");
        }

        [MenuItem(MenuPath, true)]
        static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, IsOn);
            return !EditorApplication.isPlayingOrWillChangePlaymode;
        }
    }
}
