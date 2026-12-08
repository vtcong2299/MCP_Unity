#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Feeder.Reflect.Utils;
using Feeder.ToolHost;
using UnityEditor;
using UnityEngine;

namespace Feeder.MCP.Editor.API
{
    [AiToolType]
    public partial class Tool_AssetImport
    {
        public const string AssetImportToolId = "asset-import";
        const int DefaultLimit = 100;
        const float LongClipSec = 10f;
        const float ShortClipSec = 5f;
        static readonly string[] Platforms = { "Android", "iPhone" };

        public sealed class AssetImportEntry
        {
            public string Path { get; set; } = string.Empty;
            public string Importer { get; set; } = string.Empty;
            public string Settings { get; set; } = string.Empty;
        }

        public sealed class AssetImportFlag
        {
            public string Path { get; set; } = string.Empty;
            public string Flag { get; set; } = string.Empty;
            public string Current { get; set; } = string.Empty;
            public string Suggested { get; set; } = string.Empty;
        }

        public sealed class AssetImportResult
        {
            public string Action { get; set; } = string.Empty;
            public int Total { get; set; }
            public int Shown { get; set; }
            public string? Message { get; set; }
            public List<AssetImportEntry> Assets { get; set; } = new List<AssetImportEntry>();
            public List<AssetImportFlag> Flags { get; set; } = new List<AssetImportFlag>();
        }

        [AiTool
        (
            AssetImportToolId,
            Title = "Assets / Import Settings",
            Enabled = false
        )]
        [AiSkillDescription("Read, audit for mobile and change the import settings of textures, audio clips and models, in bulk by path, folder or FindAssets filter.")]
        [AiSkillBody("Scope: `assets` lists asset paths or folders; folders are searched with `filter` (FindAssets syntax, e.g. `t:Texture2D`). " +
            "Only `filter` searches the whole Assets folder.\n\n" +
            "## Actions\n\n" +
            "- `get` - importer type and its settings as `name=value`, plus the source size (textures) or length and channels (audio).\n" +
            "- `audit` - mobile problems, one row each with the current and suggested value: Read/Write on, mipmaps on a Sprite/UI texture, " +
            "maxTextureSize far above the source, Android/iPhone left uncompressed, NPOT with PVRTC, long clip with DecompressOnLoad, " +
            "short clip with Streaming, stereo short clip. Editor, Editor Default Resources and Gizmos folders are skipped (not in a build).\n" +
            "- `set` - `settings` is a list of `name=value` (`maxTextureSize=1024`, `isReadable=false`, `android.format=ASTC_6x6`, " +
            "`iphone.maxTextureSize=1024`, `loadType=CompressedInMemory`). Each applies to every importer that has it, then the asset is reimported. " +
            "A platform `format` or `maxTextureSize` also turns the override on. `dryRun=true` only reports. An unknown name lists the allowed ones.\n\n" +
            "`limit` (default 100) caps the rows; `total` counts them all.")]
        [Description("Import settings of textures, audio and models. action: get | audit (mobile problems) | set (settings=['name=value'], dryRun). " +
            "assets: paths or folders; filter: FindAssets filter for folders or the whole project.")]
        public AssetImportResult Import
        (
            [Description("get, audit or set.")]
            string action,
            [Description("Asset paths or folders.")]
            string[]? assets = null,
            [Description("FindAssets filter for folders, e.g. 't:Texture2D'. Alone it searches Assets.")]
            string? filter = null,
            [Description("set: 'name=value' entries, e.g. 'maxTextureSize=1024', 'android.format=ASTC_6x6', 'loadType=CompressedInMemory'.")]
            string[]? settings = null,
            [Description("set: report the changes without applying them.")]
            bool dryRun = false,
            [Description("Most rows to answer. Default 100.")]
            int limit = DefaultLimit
        )
        {
            var kind = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (kind != "get" && kind != "audit" && kind != "set")
                throw new ArgumentException("action must be get, audit or set.");
            var parsed = kind == "set" ? ParseSettings(settings) : new List<(Setting setting, object value)>();
            var max = limit <= 0 ? DefaultLimit : limit;
            return MainThread.Instance.Run(() =>
            {
                var paths = Resolve(assets, filter);
                var result = new AssetImportResult { Action = kind };
                if (kind == "get")
                {
                    foreach (var path in paths)
                    {
                        var importer = AssetImporter.GetAtPath(path);
                        if (importer != null)
                            result.Assets.Add(new AssetImportEntry { Path = path, Importer = importer.GetType().Name, Settings = Describe(importer, path) });
                    }
                    result.Total = result.Assets.Count;
                }
                else if (kind == "audit")
                {
                    foreach (var path in paths.Where(p => !EditorOnly(p)))
                        Audit(AssetImporter.GetAtPath(path), path, result.Flags);
                    result.Total = result.Flags.Count;
                }
                else
                {
                    Apply(paths, parsed, dryRun, result);
                    result.Total = result.Assets.Count;
                }
                if (result.Assets.Count > max)
                    result.Assets = result.Assets.Take(max).ToList();
                if (result.Flags.Count > max)
                    result.Flags = result.Flags.Take(max).ToList();
                result.Shown = result.Assets.Count + result.Flags.Count;
                return result;
            });
        }

        // editor-only folders never reach a player build, so their import settings cost nothing on device
        static bool EditorOnly(string path)
            => path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0
                || path.StartsWith("Assets/Editor Default Resources/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("Assets/Gizmos/", StringComparison.OrdinalIgnoreCase);

        static List<string> Resolve(string[]? assets, string? filter)
        {
            var entries = (assets ?? Array.Empty<string>()).Select(a => a?.Trim().Replace('\\', '/') ?? string.Empty).Where(a => a.Length > 0).ToList();
            if (entries.Count == 0)
            {
                if (string.IsNullOrWhiteSpace(filter))
                    throw new ArgumentException("Give assets (paths or folders) or a filter.");
                entries.Add("Assets");
            }
            var paths = new List<string>();
            var missing = new List<string>();
            foreach (var entry in entries)
            {
                if (AssetDatabase.IsValidFolder(entry))
                {
                    foreach (var guid in AssetDatabase.FindAssets(filter ?? string.Empty, new[] { entry }))
                    {
                        var path = AssetDatabase.GUIDToAssetPath(guid);
                        if (!AssetDatabase.IsValidFolder(path))
                            paths.Add(path);
                    }
                }
                else if (AssetImporter.GetAtPath(entry) != null)
                    paths.Add(entry);
                else
                    missing.Add(entry);
            }
            if (missing.Count > 0)
                throw new ArgumentException("Not found: " + string.Join(", ", missing));
            return paths.Distinct().ToList();
        }

        static string Describe(AssetImporter importer, string path)
        {
            var parts = Table.Where(s => s.Importer.IsInstanceOfType(importer)).Select(s => $"{s.Name}={Text(s.Get(importer))}").ToList();
            if (importer is TextureImporter texture)
            {
                texture.GetSourceTextureWidthAndHeight(out var width, out var height);
                parts.Add($"size={width}x{height}");
            }
            else if (importer is AudioImporter)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null)
                    parts.Add($"length={clip.length.ToString("0.##", CultureInfo.InvariantCulture)}s, channels={clip.channels}");
            }
            return string.Join(", ", parts);
        }

        static void Audit(AssetImporter? importer, string path, List<AssetImportFlag> flags)
        {
            void Flag(string flag, object current, string suggested) =>
                flags.Add(new AssetImportFlag { Path = path, Flag = flag, Current = Text(current), Suggested = suggested });

            if (importer is TextureImporter texture)
            {
                texture.GetSourceTextureWidthAndHeight(out var width, out var height);
                var ui = texture.textureType == TextureImporterType.Sprite || texture.textureType == TextureImporterType.GUI;
                if (texture.isReadable)
                    Flag("read/write enabled", "isReadable=true", "isReadable=false");
                if (ui && texture.mipmapEnabled)
                    Flag("mipmaps on a sprite/UI texture", "mipmapEnabled=true", "mipmapEnabled=false");
                var fit = Math.Max(32, Mathf.NextPowerOfTwo(Math.Max(width, height)));
                if (width > 0 && texture.maxTextureSize >= fit * 4)
                    Flag("maxTextureSize far above the source", $"maxTextureSize={texture.maxTextureSize} (source {width}x{height})", $"maxTextureSize={fit}");
                foreach (var platform in Platforms)
                {
                    var settings = texture.GetPlatformTextureSettings(platform);
                    var prefix = platform == "iPhone" ? "iphone" : "android";
                    if (!settings.overridden && texture.textureCompression == TextureImporterCompression.Uncompressed)
                        Flag($"{platform}: no override and uncompressed", "compression=Uncompressed", $"{prefix}.format=ASTC_6x6");
                    else if (settings.overridden && IsUncompressed(settings.format))
                        Flag($"{platform}: uncompressed format", $"{prefix}.format={settings.format}", $"{prefix}.format=ASTC_6x6");
                    if (settings.overridden && settings.format.ToString().StartsWith("PVRTC") && (!Mathf.IsPowerOfTwo(width) || !Mathf.IsPowerOfTwo(height)) &&
                        texture.npotScale == TextureImporterNPOTScale.None)
                        Flag($"{platform}: NPOT texture with PVRTC cannot compress", $"{prefix}.format={settings.format} ({width}x{height})", $"{prefix}.format=ASTC_6x6");
                }
            }
            else if (importer is AudioImporter audio)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null)
                    return;
                var load = audio.defaultSampleSettings.loadType;
                var length = clip.length.ToString("0.#", CultureInfo.InvariantCulture);
                if (clip.length > LongClipSec && load == AudioClipLoadType.DecompressOnLoad)
                    Flag("long clip decompressed on load", $"loadType=DecompressOnLoad ({length}s)", "loadType=CompressedInMemory or Streaming");
                if (clip.length <= ShortClipSec && load == AudioClipLoadType.Streaming)
                    Flag("short clip streamed", $"loadType=Streaming ({length}s)", "loadType=DecompressOnLoad");
                if (clip.length <= ShortClipSec && clip.channels > 1 && !audio.forceToMono)
                    Flag("stereo sound effect", $"forceToMono=false ({clip.channels} channels)", "forceToMono=true");
            }
        }

        static bool IsUncompressed(TextureImporterFormat format) => format switch
        {
            TextureImporterFormat.RGBA32 or TextureImporterFormat.ARGB32 or TextureImporterFormat.RGB24 or
            TextureImporterFormat.RGBA16 or TextureImporterFormat.ARGB16 or TextureImporterFormat.RGB16 or
            TextureImporterFormat.RGBAHalf or TextureImporterFormat.RGBAFloat => true,
            _ => false,
        };

        static void Apply(List<string> paths, List<(Setting setting, object value)> parsed, bool dryRun, AssetImportResult result)
        {
            var changed = new List<AssetImporter>();
            foreach (var path in paths)
            {
                var importer = AssetImporter.GetAtPath(path);
                if (importer == null)
                    continue;
                var changes = new List<string>();
                foreach (var (setting, value) in parsed)
                {
                    if (!setting.Importer.IsInstanceOfType(importer))
                        continue;
                    var before = Text(setting.Get(importer));
                    var after = Text(value);
                    if (before == after)
                        continue;
                    if (!dryRun)
                        setting.Set(importer, value);
                    changes.Add($"{setting.Name}: {before} -> {after}");
                }
                if (changes.Count == 0)
                    continue;
                if (!dryRun)
                    changed.Add(importer);
                result.Assets.Add(new AssetImportEntry { Path = path, Importer = importer.GetType().Name, Settings = string.Join(", ", changes) });
            }
            foreach (var importer in changed)
                importer.SaveAndReimport();
            result.Message = dryRun
                ? $"Dry run: {result.Assets.Count} of {paths.Count} assets would change."
                : $"{changed.Count} of {paths.Count} assets changed and reimported.";
        }

        static List<(Setting setting, object value)> ParseSettings(string[]? settings)
        {
            var list = new List<(Setting setting, object value)>();
            foreach (var raw in settings ?? Array.Empty<string>())
            {
                var at = raw?.IndexOf('=') ?? -1;
                if (at <= 0)
                    throw new ArgumentException($"Setting '{raw}' must be name=value.");
                var name = raw!.Substring(0, at).Trim();
                if (name.StartsWith("ios.", StringComparison.OrdinalIgnoreCase))
                    name = "iphone." + name.Substring(4);
                var value = raw.Substring(at + 1).Trim();
                var matches = Table.Where(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 0)
                    throw new ArgumentException($"Unknown setting '{name}'. Allowed: {string.Join(", ", Table.Select(s => s.Name).Distinct())}.");
                foreach (var setting in matches)
                {
                    try
                    {
                        list.Add((setting, setting.Parse(value)));
                    }
                    catch (Exception e) when (!(e is ArgumentException))
                    {
                        throw new ArgumentException($"'{value}' is not a valid value for {name}.");
                    }
                }
            }
            if (list.Count == 0)
                throw new ArgumentException("set needs settings, e.g. ['maxTextureSize=1024'].");
            return list;
        }

        static string Text(object value) => value switch
        {
            bool b => b ? "true" : "false",
            float f => f.ToString("0.##", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };

        sealed class Setting
        {
            public string Name = string.Empty;
            public Type Importer = typeof(AssetImporter);
            public Func<AssetImporter, object> Get = _ => string.Empty;
            public Action<AssetImporter, object> Set = (_, _) => { };
            public Func<string, object> Parse = v => v;
        }

        static object Bool(string v) => bool.Parse(v);
        static object Int(string v) => int.Parse(v, CultureInfo.InvariantCulture);
        static object Quality(string v)
        {
            var quality = float.Parse(v, CultureInfo.InvariantCulture);
            return Mathf.Clamp01(quality > 1f ? quality / 100f : quality);
        }

        static Func<string, object> EnumOf<T>() where T : struct, System.Enum => v =>
        {
            if (System.Enum.TryParse<T>(v, true, out var parsed) && System.Enum.IsDefined(typeof(T), parsed))
                return parsed;
            throw new ArgumentException($"'{v}' is not one of {string.Join(", ", System.Enum.GetNames(typeof(T)))}.");
        };

        static Setting Tex(string name, Func<TextureImporter, object> get, Action<TextureImporter, object> set, Func<string, object> parse) => new Setting
            { Name = name, Importer = typeof(TextureImporter), Get = i => get((TextureImporter)i), Set = (i, v) => set((TextureImporter)i, v), Parse = parse };

        static Setting Audio(string name, Func<AudioImporter, object> get, Action<AudioImporter, object> set, Func<string, object> parse) => new Setting
            { Name = name, Importer = typeof(AudioImporter), Get = i => get((AudioImporter)i), Set = (i, v) => set((AudioImporter)i, v), Parse = parse };

        static Setting Model(string name, Func<ModelImporter, object> get, Action<ModelImporter, object> set, Func<string, object> parse) => new Setting
            { Name = name, Importer = typeof(ModelImporter), Get = i => get((ModelImporter)i), Set = (i, v) => set((ModelImporter)i, v), Parse = parse };

        static Setting Sample(string name, Func<AudioImporterSampleSettings, object> get, Func<AudioImporterSampleSettings, object, AudioImporterSampleSettings> set, Func<string, object> parse) =>
            Audio(name, a => get(a.defaultSampleSettings), (a, v) => a.defaultSampleSettings = set(a.defaultSampleSettings, v), parse);

        static IEnumerable<Setting> PlatformSettings(string platform)
        {
            var prefix = platform == "iPhone" ? "iphone." : "android.";
            TextureImporterPlatformSettings Read(TextureImporter t) => t.GetPlatformTextureSettings(platform);
            void Write(TextureImporter t, Action<TextureImporterPlatformSettings> change)
            {
                var settings = t.GetPlatformTextureSettings(platform);
                change(settings);
                t.SetPlatformTextureSettings(settings);
            }
            yield return Tex(prefix + "overridden", t => Read(t).overridden, (t, v) => Write(t, s => s.overridden = (bool)v), Bool);
            yield return Tex(prefix + "maxTextureSize", t => Read(t).maxTextureSize, (t, v) => Write(t, s => { s.overridden = true; s.maxTextureSize = (int)v; }), Int);
            yield return Tex(prefix + "format", t => Read(t).format, (t, v) => Write(t, s => { s.overridden = true; s.format = (TextureImporterFormat)v; }), EnumOf<TextureImporterFormat>());
        }

        static readonly List<Setting> Table = new List<Setting>
        {
            Tex("textureType", t => t.textureType, (t, v) => t.textureType = (TextureImporterType)v, EnumOf<TextureImporterType>()),
            Tex("spriteMode", t => t.spriteImportMode, (t, v) => t.spriteImportMode = (SpriteImportMode)v, EnumOf<SpriteImportMode>()),
            Tex("maxTextureSize", t => t.maxTextureSize, (t, v) => t.maxTextureSize = (int)v, Int),
            Tex("compression", t => t.textureCompression, (t, v) => t.textureCompression = (TextureImporterCompression)v, EnumOf<TextureImporterCompression>()),
            Tex("crunched", t => t.crunchedCompression, (t, v) => t.crunchedCompression = (bool)v, Bool),
            Tex("mipmapEnabled", t => t.mipmapEnabled, (t, v) => t.mipmapEnabled = (bool)v, Bool),
            Tex("isReadable", t => t.isReadable, (t, v) => t.isReadable = (bool)v, Bool),
            Tex("filterMode", t => t.filterMode, (t, v) => t.filterMode = (FilterMode)v, EnumOf<FilterMode>()),
            Tex("alphaIsTransparency", t => t.alphaIsTransparency, (t, v) => t.alphaIsTransparency = (bool)v, Bool),
            Tex("npot", t => t.npotScale, (t, v) => t.npotScale = (TextureImporterNPOTScale)v, EnumOf<TextureImporterNPOTScale>()),
        }
        .Concat(PlatformSettings("Android"))
        .Concat(PlatformSettings("iPhone"))
        .Concat(new[]
        {
            Audio("forceToMono", a => a.forceToMono, (a, v) => a.forceToMono = (bool)v, Bool),
            Audio("loadInBackground", a => a.loadInBackground, (a, v) => a.loadInBackground = (bool)v, Bool),
            Sample("preload", s => s.preloadAudioData, (s, v) => { s.preloadAudioData = (bool)v; return s; }, Bool),
            Sample("loadType", s => s.loadType, (s, v) => { s.loadType = (AudioClipLoadType)v; return s; }, EnumOf<AudioClipLoadType>()),
            Sample("compressionFormat", s => s.compressionFormat, (s, v) => { s.compressionFormat = (AudioCompressionFormat)v; return s; }, EnumOf<AudioCompressionFormat>()),
            Sample("quality", s => s.quality, (s, v) => { s.quality = (float)v; return s; }, Quality),
            Sample("sampleRateSetting", s => s.sampleRateSetting, (s, v) => { s.sampleRateSetting = (AudioSampleRateSetting)v; return s; }, EnumOf<AudioSampleRateSetting>()),
            Model("isReadable", m => m.isReadable, (m, v) => m.isReadable = (bool)v, Bool),
            Model("meshCompression", m => m.meshCompression, (m, v) => m.meshCompression = (ModelImporterMeshCompression)v, EnumOf<ModelImporterMeshCompression>()),
            Model("importAnimation", m => m.importAnimation, (m, v) => m.importAnimation = (bool)v, Bool),
            Model("materialImportMode", m => m.materialImportMode, (m, v) => m.materialImportMode = (ModelImporterMaterialImportMode)v, EnumOf<ModelImporterMaterialImportMode>()),
        })
        .ToList();
    }
}
