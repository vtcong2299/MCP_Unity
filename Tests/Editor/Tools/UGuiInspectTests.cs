#nullable enable
#if MATRIX_UGUI
using Feeder.MCP.Editor.API;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Feeder.MCP.Editor.Tests.Tools
{
    public sealed class UGuiInspectTests
    {
        const string CanvasName = "MxTestUGuiCanvas";
        readonly Tool_UGui tool = new Tool_UGui();
        Scene previousActive;
        Scene temp;

        [SetUp]
        public void SetUp()
        {
            previousActive = SceneManager.GetActiveScene();
            temp = default;
            if (!string.IsNullOrEmpty(previousActive.path))
            {
                temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(temp);
            }
            Build();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                if (root.name.StartsWith("MxTest"))
                    Object.DestroyImmediate(root);
            if (previousActive.IsValid() && previousActive.isLoaded)
                SceneManager.SetActiveScene(previousActive);
            if (temp.IsValid())
                EditorSceneManager.CloseScene(temp, true);
        }

        [Test]
        public void Inspect_FlagsOverflowingText_AndCoveredButton()
        {
            var output = tool.Inspect(CanvasName);
            StringAssert.Contains("[0.0] Label (Text)", output);
            StringAssert.Contains("TEXT-OVERFLOW-Y", output);
            StringAssert.Contains("BUTTON-COVERED by " + CanvasName + "/Cover", output);
        }

        [Test]
        public void Inspect_OnlyIssues_ListsJustFlaggedLines()
        {
            var output = tool.Inspect(CanvasName, onlyIssues: true);
            StringAssert.Contains(CanvasName + "/Label", output);
            StringAssert.Contains(CanvasName + "/Button", output);
            StringAssert.DoesNotContain(CanvasName + "/Cover ", output);
        }

        [Test]
        public void Inspect_UnknownRoot_ReturnsError()
        {
            StringAssert.StartsWith("[Error]", tool.Inspect("MxTestUGuiMissing"));
        }

        static void Build()
        {
            var canvasGo = new GameObject(CanvasName, typeof(RectTransform), typeof(Canvas));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            ((RectTransform)canvasGo.transform).sizeDelta = new Vector2(800, 600);

            var label = Child(canvasGo.transform, "Label", new Vector2(0, 200), new Vector2(100, 20)).AddComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 14;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.text = "This text is far too long to fit inside a box that is only one hundred units wide";

            var button = Child(canvasGo.transform, "Button", new Vector2(0, -100), new Vector2(160, 40));
            button.AddComponent<Image>();
            button.AddComponent<Button>();

            Child(canvasGo.transform, "Cover", new Vector2(0, -100), new Vector2(200, 80)).AddComponent<Image>();
        }

        static GameObject Child(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            return go;
        }
    }
}
#endif
