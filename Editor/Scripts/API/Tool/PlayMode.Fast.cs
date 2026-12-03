#nullable enable
using System;
using System.ComponentModel;
using Feeder.MCP.Editor.Vtc;
using Feeder.ToolHost;
using Feeder.ToolHost.Common.Model;
using Feeder.Reflect.Utils;
using UnityEditor;

namespace Feeder.MCP.Editor.API
{
    [AiToolType]
    public partial class Tool_PlayModeFast
    {
        public const string PlayModeFastToolId = "playmode-fast";

        [AiTool
        (
            PlayModeFastToolId,
            Title = "Play Mode / Fast enter (no domain reload)",
            Enabled = false
        )]
        [AiSkillDescription("Checks or switches Enter Play Mode without a domain reload, which skips the reload on every Play. " +
            "'audit' lists writable static fields in project code (Assets/) that no [RuntimeInitializeOnLoadMethod] resets; " +
            "'on' refuses while any remain unless force is true; 'off' restores the normal reload.")]
        [Description("Audit static fields, or turn Enter Play Mode without domain reload on/off.")]
        public ResponseCallTool Run
        (
            [Description("'audit' (default), 'on' or 'off'.")]
            string action = "audit",
            [Description("With 'on': turn it on even when the audit still lists fields.")]
            bool force = false,
            [Description("Maximum number of fields listed.")]
            int maxResults = 100
        )
        {
            try
            {
                return ResponseCallTool.Success(MainThread.Instance.Run(() =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode)
                        throw new InvalidOperationException("Stop Play mode first.");
                    switch ((action ?? "audit").Trim().ToLowerInvariant())
                    {
                        case "off":
                            FastPlayMode.Set(false);
                            return FastPlayMode.Report(Array.Empty<string>(), maxResults);
                        case "on":
                            var risky = FastPlayMode.Audit();
                            if (risky.Count > 0 && !force)
                                return "Not turned on.\n" + FastPlayMode.Report(risky, maxResults);
                            FastPlayMode.Set(true);
                            return FastPlayMode.Report(risky, maxResults);
                        case "audit":
                            return FastPlayMode.Report(FastPlayMode.Audit(), maxResults);
                        default:
                            throw new ArgumentOutOfRangeException(nameof(action), action, "Use 'audit', 'on' or 'off'.");
                    }
                }));
            }
            catch (Exception e)
            {
                return ResponseCallTool.Error((e is AggregateException a ? a.InnerException ?? e : e).Message);
            }
        }
    }
}
