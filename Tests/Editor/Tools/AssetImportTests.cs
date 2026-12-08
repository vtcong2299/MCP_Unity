#nullable enable

using System;
using System.IO;
using System.Linq;
using Feeder.MCP.Editor.API;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Feeder.MCP.Editor.Tests.Tools
{
    public sealed class AssetImportTests
    {
        const string Folder = "Assets/_MxTestImport";
        const string PngPath = Folder + "/MxTest.png";
        readonly Tool_AssetImport tool = new Tool_AssetImport();

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets", "_MxTestImport");
            var texture = new Texture2D(100, 60, TextureFormat.RGBA32, false);
            try
            {
                File.WriteAllBytes(PngPath, texture.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
            AssetDatabase.ImportAsset(PngPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(PngPath);
            importer.isReadable = true;
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Folder);
        }

        [Test]
        public void Get_ReportsTextureSettings()
        {
            var result = tool.Import("get", new[] { Folder }, "t:Texture2D");
            var entry = result.Assets.Single();
            Assert.AreEqual(PngPath, entry.Path);
            Assert.AreEqual("TextureImporter", entry.Importer);
            StringAssert.Contains("isReadable=true", entry.Settings);
            StringAssert.Contains("size=100x60", entry.Settings);
            StringAssert.Contains("android.format=", entry.Settings);
        }

        [Test]
        public void Audit_FlagsReadWriteAndOversizedMax()
        {
            var result = tool.Import("audit", new[] { PngPath });
            Assert.IsTrue(result.Flags.Any(f => f.Flag.Contains("read/write") && f.Suggested == "isReadable=false"));
            Assert.IsTrue(result.Flags.Any(f => f.Flag.Contains("maxTextureSize") && f.Suggested == "maxTextureSize=128"));
        }

        [Test]
        public void Set_DryRunReportsWithoutChanging()
        {
            var result = tool.Import("set", new[] { PngPath }, settings: new[] { "isReadable=false", "android.maxTextureSize=256" }, dryRun: true);
            var entry = result.Assets.Single();
            StringAssert.Contains("isReadable: true -> false", entry.Settings);
            StringAssert.Contains("android.maxTextureSize:", entry.Settings);
            var importer = (TextureImporter)AssetImporter.GetAtPath(PngPath);
            Assert.IsTrue(importer.isReadable);
            Assert.IsFalse(importer.GetPlatformTextureSettings("Android").overridden);
        }

        [Test]
        public void Set_AppliesAndReimports()
        {
            tool.Import("set", new[] { PngPath }, settings: new[] { "isReadable=false", "maxTextureSize=256", "android.maxTextureSize=128" });
            var importer = (TextureImporter)AssetImporter.GetAtPath(PngPath);
            Assert.IsFalse(importer.isReadable);
            Assert.AreEqual(256, importer.maxTextureSize);
            var android = importer.GetPlatformTextureSettings("Android");
            Assert.IsTrue(android.overridden);
            Assert.AreEqual(128, android.maxTextureSize);
            Assert.IsEmpty(tool.Import("audit", new[] { PngPath }).Flags.Where(f => f.Flag.Contains("read/write")));
        }

        [Test]
        public void Set_UnknownSettingListsAllowedNames()
        {
            var error = Assert.Throws<ArgumentException>(() => tool.Import("set", new[] { PngPath }, settings: new[] { "bogus=1" }));
            StringAssert.Contains("maxTextureSize", error!.Message);
        }
    }
}
