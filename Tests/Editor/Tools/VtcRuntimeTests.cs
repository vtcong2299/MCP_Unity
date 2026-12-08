#nullable enable

using System;
using Feeder.MCP.Editor.API;
using NUnit.Framework;

namespace Feeder.MCP.Editor.Tests.Tools
{
    public sealed class VtcRuntimeTests
    {
        readonly Tool_VtcRuntime tool = new Tool_VtcRuntime();

        [Test]
        public void Detect_ListsThePackages()
        {
            var text = tool.Inspect("detect");
            StringAssert.Contains("VTC_UI", text);
            StringAssert.Contains("VTC_FastSave", text);
        }

        [Test]
        public void MissingPackage_AnswersNotInstalled()
        {
            var text = Tool_VtcRuntime.RequirePackage("VTC_Missing", "Vtcong.NoSuch.Type", _ => "found");
            Assert.AreEqual("[not-installed] VTC_Missing is not in this project", text);
        }

        [TestCase("ui")]
        [TestCase("fsm")]
        [TestCase("pool")]
        [TestCase("events")]
        public void ReadActions_DoNotThrow(string action)
        {
            Assert.IsFalse(string.IsNullOrEmpty(tool.Inspect(action)));
        }

        [Test]
        public void PanelOpen_RefusedInEditMode()
        {
            var text = tool.Inspect("panel-open", name: "AnyPanel");
            Assert.IsTrue(text.StartsWith("[edit-mode]") || text.StartsWith("[not-installed]"), text);
        }

        [Test]
        public void UnknownAction_Throws()
        {
            Assert.Throws<ArgumentException>(() => tool.Inspect("nope"));
        }
    }
}
