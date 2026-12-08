#nullable enable
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using Feeder.MCP.Editor.Activity;
using Feeder.Reflect.Utils;
using Feeder.ToolHost;
using Feeder.ToolHost.Common.Model;
using UnityEditor;
using UnityEngine;
#if MATRIX_UGUI
using System.Collections.Generic;
using Feeder.MCP.Editor.Playtest;
using Feeder.MCP.Editor.Watch;
using UnityEngine.EventSystems;
#endif
#if MATRIX_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
#endif

namespace Feeder.MCP.Editor.API
{
    [AiToolType]
    public partial class Tool_PlayControl
    {
        public const string PlayControlToolId = "play-control";
        const int MaxFrames = 300;
        const float MaxTimeScale = 100f;
        static readonly TimeSpan FrameWait = TimeSpan.FromSeconds(2);
        static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(20);
        static readonly Action ResetTimeScale = () => Time.timeScale = 1f;

        [AiTool
        (
            PlayControlToolId,
            Title = "Editor / Play Control",
            Enabled = false
        )]
        [AiSkillDescription("Drive a running game: read time state, change Time.timeScale, pause, resume, step frames, press a key (Input System) or tap a uGUI point.")]
        [AiSkillBody("Every action except `status` needs play mode; enter it with `editor-application-set-state`.\n\n" +
            "## Actions\n\n" +
            "- `status` - isPlaying, isPaused, timeScale, frameCount, time, fixedDeltaTime, targetFrameRate.\n" +
            "- `timescale` + `value` (0-100) - sets Time.timeScale; it goes back to 1 when play mode ends.\n" +
            "- `pause` / `resume`.\n" +
            "- `step` + `frames` (default 1, max 300) - pauses if needed, then advances that many frames; answers the new frameCount.\n" +
            "- `key` + `key` (Input System `Key` name such as `Space`, `A`, `Digit1`, `Enter`, or a KeyCode name) + `holdFrames` (default 1) - " +
            "presses the key on the Input System keyboard, holds it for that many frames, then releases. " +
            "Needs the Input System package; code that reads the legacy `Input` class cannot be driven.\n" +
            "- `tap` + `x`, `y` (Game view pixels, origin bottom-left) - a uGUI pointer down/up/click on the top raycast hit; answers the object that got it.")]
        [Description("Play mode control. action: status | timescale (value) | pause | resume | step (frames) | key (key, holdFrames) | tap (x, y Game view pixels, bottom-left).")]
        public async Task<ResponseCallTool> Control
        (
            [Description("status, timescale, pause, resume, step, key or tap.")]
            string action,
            [Description("timescale: Time.timeScale, 0-100.")]
            float? value = null,
            [Description("step: frames to advance, 1-300. Default 1.")]
            int frames = 1,
            [Description("key: Input System Key name (Space, A, Digit1, Enter) or KeyCode name.")]
            string? key = null,
            [Description("key: frames to hold the key down. Default 1.")]
            int holdFrames = 1,
            [Description("tap: x in Game view pixels from the left.")]
            float? x = null,
            [Description("tap: y in Game view pixels from the bottom.")]
            float? y = null
        )
        {
            var kind = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (kind == "status")
                return ResponseCallTool.Success(await MainThread.Instance.RunAsync(() => Status()));
            if (kind != "timescale" && kind != "pause" && kind != "resume" && kind != "step" && kind != "key" && kind != "tap")
                return ResponseCallTool.Error("action must be status, timescale, pause, resume, step, key or tap.");
            if (!await MainThread.Instance.RunAsync(() => EditorApplication.isPlaying))
                return ResponseCallTool.Error($"'{kind}' works only in play mode; enter it with editor-application-set-state.");
            switch (kind)
            {
                case "timescale":
                    if (value == null || value < 0f || value > MaxTimeScale)
                        return ResponseCallTool.Error("timescale needs value between 0 and 100.");
                    var scale = value.Value;
                    return ResponseCallTool.Success(await MainThread.Instance.RunAsync(() =>
                    {
                        var before = Time.timeScale;
                        Time.timeScale = scale;
                        PlaySessionGuard.Arm(ResetTimeScale);
                        return $"timeScale {Num(before)} -> {Num(Time.timeScale)} (back to 1 when play mode ends).";
                    }));
                case "pause":
                case "resume":
                    return ResponseCallTool.Success(await MainThread.Instance.RunAsync(() =>
                    {
                        EditorApplication.isPaused = kind == "pause";
                        return Status();
                    }));
                case "step":
                    return await Step(frames);
                case "key":
                    return await PressKey(key, holdFrames);
                default:
                    if (x == null || y == null)
                        return ResponseCallTool.Error("tap needs x and y.");
                    var point = new Vector2(x.Value, y.Value);
                    return await MainThread.Instance.RunAsync(() => Tap(point.x, point.y));
            }
        }

        static string Status() =>
            $"isPlaying={B(EditorApplication.isPlaying)} isPaused={B(EditorApplication.isPaused)} timeScale={Num(Time.timeScale)} " +
            $"frameCount={Time.frameCount} time={Num(Time.time)} fixedDeltaTime={Num(Time.fixedDeltaTime)} targetFrameRate={Application.targetFrameRate}";

        static string B(bool value) => value ? "true" : "false";
        static string Num(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        static async Task<ResponseCallTool> Step(int frames)
        {
            if (frames < 1 || frames > MaxFrames)
                return ResponseCallTool.Error($"frames must be 1-{MaxFrames}.");
            var start = await MainThread.Instance.RunAsync(() =>
            {
                EditorApplication.isPaused = true;
                return Time.frameCount;
            });
            var clock = Stopwatch.StartNew();
            var done = 0;
            while (done < frames && clock.Elapsed < CallLimit)
            {
                var before = await MainThread.Instance.RunAsync(() =>
                {
                    EditorApplication.Step();
                    return Time.frameCount;
                });
                var frameClock = Stopwatch.StartNew();
                while (await MainThread.Instance.RunAsync(() => Time.frameCount) == before && frameClock.Elapsed < FrameWait)
                    await Task.Delay(5).ConfigureAwait(false);
                if (frameClock.Elapsed >= FrameWait)
                    break;
                done++;
            }
            var end = await MainThread.Instance.RunAsync(() => Time.frameCount);
            var message = $"Stepped {done} of {frames} frames, paused: frameCount {start} -> {end}.";
            return done == frames
                ? ResponseCallTool.Success(message)
                : ResponseCallTool.Error(message + " The Editor stopped advancing frames; click into the Unity window so it updates, then step again.");
        }

#if MATRIX_INPUT_SYSTEM
        static async Task<ResponseCallTool> PressKey(string? name, int holdFrames)
        {
            if (!TryKey(name, out var key))
                return ResponseCallTool.Error($"Unknown key '{name}'. Use an Input System Key name such as Space, A, Digit1, Enter, LeftArrow, or a KeyCode name.");
            var hold = Math.Clamp(holdFrames, 1, MaxFrames);
            var start = await MainThread.Instance.RunAsync(() =>
            {
                var keyboard = Keyboard.current;
                if (keyboard == null)
                    return -1;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                return Time.frameCount;
            });
            if (start < 0)
                return ResponseCallTool.Error("No Input System keyboard device exists.");
            var clock = Stopwatch.StartNew();
            while (await MainThread.Instance.RunAsync(() => Time.frameCount) < start + hold && clock.Elapsed < CallLimit)
                await Task.Delay(5).ConfigureAwait(false);
            var end = await MainThread.Instance.RunAsync(() =>
            {
                var keyboard = Keyboard.current;
                if (keyboard != null)
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                return Time.frameCount;
            });
            var held = end - start;
            return held >= hold
                ? ResponseCallTool.Success($"Pressed {key} for {held} frames (frameCount {start} -> {end}).")
                : ResponseCallTool.Error($"Pressed {key} but only {held} of {hold} frames passed before release; the game is paused or the Editor is not updating.");
        }

        static bool TryKey(string? name, out Key key)
        {
            key = UnityEngine.InputSystem.Key.None;
            var text = name?.Trim() ?? string.Empty;
            if (text.Length == 0)
                return false;
            if (Enum.TryParse(text, true, out key) && key != UnityEngine.InputSystem.Key.None)
                return true;
            if (!Enum.TryParse<KeyCode>(text, true, out var code))
                return false;
            var mapped = code switch
            {
                >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => "Digit" + (code - KeyCode.Alpha0),
                >= KeyCode.Keypad0 and <= KeyCode.Keypad9 => "Numpad" + (code - KeyCode.Keypad0),
                KeyCode.Return => "Enter",
                KeyCode.KeypadEnter => "NumpadEnter",
                KeyCode.LeftControl => "LeftCtrl",
                KeyCode.RightControl => "RightCtrl",
                KeyCode.LeftCommand => "LeftMeta",
                KeyCode.RightCommand => "RightMeta",
                KeyCode.BackQuote => "Backquote",
                _ => code.ToString(),
            };
            return Enum.TryParse(mapped, true, out key) && key != UnityEngine.InputSystem.Key.None;
        }
#else
        static Task<ResponseCallTool> PressKey(string? name, int holdFrames) => Task.FromResult(ResponseCallTool.Error(
            "Key presses need the Input System package (com.unity.inputsystem). The legacy Input Manager has no public way to inject input, " +
            "so code that reads Input.GetKey cannot be driven; call the method the key triggers through script-execute instead."));
#endif

        static ResponseCallTool Tap(float x, float y)
        {
#if MATRIX_UGUI
            var eventSystem = EventSystem.current;
            if (eventSystem == null)
                return ResponseCallTool.Error("No active EventSystem in the scene.");
            if (x < 0 || y < 0 || x > Screen.width || y > Screen.height)
                return ResponseCallTool.Error($"({Num(x)}, {Num(y)}) is outside the Game view ({Screen.width}x{Screen.height}).");
            var screen = new Vector2(x, y);
            var hits = new List<RaycastResult>();
            eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = screen }, hits);
            var top = hits.Count > 0 ? hits[0].gameObject : null;
            if (top == null)
                return ResponseCallTool.Error($"No uGUI raycast target at ({Num(x)}, {Num(y)}).");
            PlaytestScene.Click(top, screen);
            var handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(top);
            return ResponseCallTool.Success(handler == null
                ? $"Tapped {WatchTargets.PathOf(top)}; it has no click handler."
                : $"Tapped {WatchTargets.PathOf(top)}; click went to {WatchTargets.PathOf(handler)}.");
#else
            return ResponseCallTool.Error("tap needs uGUI (com.unity.ugui).");
#endif
        }
    }
}
