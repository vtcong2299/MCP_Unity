#nullable enable

using System.IO;
using System.Linq;
using Feeder.MCP.Editor.API;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Feeder.MCP.Editor.Tests.Tools
{
    public sealed class ProjectAuditTests
    {
        const string Root = "Assets/_MxTestAudit";

        readonly Tool_ProjectAudit tool = new Tool_ProjectAudit();

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(Root))
                AssetDatabase.CreateFolder("Assets", "_MxTestAudit");
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Root);
            if (Directory.Exists(Root))
                Directory.Delete(Root, true);
            if (File.Exists(Root + ".meta"))
                File.Delete(Root + ".meta");
            AssetDatabase.Refresh();
        }

        static MatrixTestData Create(string name, Object? link = null)
        {
            var data = ScriptableObject.CreateInstance<MatrixTestData>();
            var path = Root + "/" + name + ".asset";
            AssetDatabase.CreateAsset(data, path);
            if (link != null)
            {
                using var so = new SerializedObject(data);
                so.FindProperty("link").objectReferenceValue = link;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return data;
        }

        [Test]
        public void ReferencesTo_ListsTheAssetThatLinksTheTarget()
        {
            var target = Create("Target");
            Create("Holder", target);
            Create("Loose");

            var result = tool.Audit("references-to", Root + "/Target.asset", Root);

            CollectionAssert.AreEqual(new[] { Root + "/Holder.asset" }, result.Rows.Select(r => r.Asset).ToArray());
            Assert.AreEqual(1, result.Total);
            Assert.IsFalse(result.Truncated);

            var byGuid = tool.Audit("references-to", AssetDatabase.AssetPathToGUID(Root + "/Target.asset"), Root);
            Assert.AreEqual(1, byGuid.Total);
        }

        [Test]
        public void MissingRefs_ReportsALinkToADeletedAsset()
        {
            var gone = Create("Gone");
            Create("Orphan", gone);
            AssetDatabase.DeleteAsset(Root + "/Gone.asset");

            var result = tool.Audit("missing-refs", folder: Root);

            var row = result.Rows.Single(r => r.Asset == Root + "/Orphan.asset");
            Assert.AreEqual("link", row.Property);
            Assert.AreEqual(nameof(MatrixTestData), row.Component);
        }

        [Test]
        public void Limit_TruncatesRowsButKeepsTotal()
        {
            var target = Create("Target");
            Create("HolderA", target);
            Create("HolderB", target);

            var result = tool.Audit("references-to", Root + "/Target.asset", Root, limit: 1);

            Assert.AreEqual(2, result.Total);
            Assert.AreEqual(1, result.Rows.Count);
            Assert.IsTrue(result.Truncated);
        }

        [Test]
        public void UnknownActionThrows()
        {
            Assert.Throws<System.ArgumentException>(() => tool.Audit("nope"));
        }
    }
}
