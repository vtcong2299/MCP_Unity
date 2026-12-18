#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Feeder.MCP.Editor.API;
using Feeder.MCP.Editor.Utils;
using Feeder.ToolHost.Skills;
using NUnit.Framework;

namespace Feeder.MCP.Editor.Tests.Utils
{
    public sealed class VfxSkillTests
    {
        sealed class Skill : ISkillContent
        {
            public string Name { get; set; } = string.Empty;
            public string? Description => "test";
            public string? SkillDescription => "test";
            public string Content => "# Test";
            public bool Enabled => true;
        }

        string _root = string.Empty;

        string VfxFile => Path.Combine(_root, Skill_Vfx.SkillId, "SKILL.md");

        [SetUp]
        public void SetUp() => _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "MxVfxSkill_" + Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        void Generate(params string[]? enabledTools)
        {
            var generator = new UnitySkillFileGenerator { EnabledTools = () => enabledTools };
            IEnumerable<ISkillContent> skills = new ISkillContent[] { new Skill { Name = Skill_Vfx.SkillId }, new Skill { Name = "matrix-other" } };
            Assert.IsTrue(generator.Generate(skills, _root));
            Assert.IsTrue(File.Exists(Path.Combine(_root, "matrix-other", "SKILL.md")));
        }

        [Test]
        public void AVfxToolIsEnabled_SkillIsWritten()
        {
            Generate("rql-query", "vfx-apply");
            Assert.IsTrue(File.Exists(VfxFile));
        }

        [Test]
        public void NoVfxToolIsEnabled_SkillIsRemoved()
        {
            Generate("vfx-apply");
            Generate("rql-query", "vtc-vfx");
            Assert.IsFalse(File.Exists(VfxFile));
        }

        [Test]
        public void ToolsAreNotLoadedYet_SkillIsLeftAlone()
        {
            Generate("vfx-apply");
            Generate(null);
            Assert.IsTrue(File.Exists(VfxFile));
        }
    }
}
