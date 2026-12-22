using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Orbiters.Toolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// An avatar root's row at the widths the Hierarchy is docked at: the names keep their room, the drop field goes from its
    /// words to a square, and nothing on a line runs over its neighbour or out of the lines.
    /// </summary>
    public sealed class MixerHierarchyAvatarRowTests
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private const string ShortName = "Fixture Avatar1", LongName = "Rexouium Masculine Winter Edition 2026 (Copy)";
        private FixtureScene fixture;
        private Scene activeBefore;
        private Object[] selectionBefore;
        private GameObject root;
        private System.Func<GameObject, VrchatAvatarFacts> describeBefore;

        private sealed class DropTool : IAvatarObjectTool
        {
            public bool TakesDrops(GameObject avatarRoot) => true;
            public bool Busy(GameObject avatarRoot) => false;
            public void Drop(GameObject avatarRoot, string[] paths) { }
            public bool AsksForRefit(GameObject item) => false;
            public void Refit(GameObject item) { }
        }

        [SetUp]
        public void SetUp()
        {
            selectionBefore = Selection.objects;
            activeBefore = SceneManager.GetActiveScene();
            describeBefore = HierarchyVrchat.Describe;
            fixture = FixtureScene.Open("MixerAvatarRowFixture");
            root = new GameObject("Avatar row fixture");
            SceneManager.MoveGameObjectToScene(root, fixture.Scene);
            HierarchyVrchat.Describe = _ => new VrchatAvatarFacts { BlueprintId = "avtr_test", UploadedName = "Orbiters", Visibility = "Public", Rank = "Very Poor", RankPlatform = "Windows" };
        }

        [TearDown]
        public void TearDown()
        {
            HierarchyVrchat.Describe = describeBefore;
            Selection.objects = selectionBefore;
            fixture?.Close();
            fixture = null;
            if (activeBefore.IsValid() && activeBefore.isLoaded && SceneManager.GetActiveScene() != activeBefore) SceneManager.SetActiveScene(activeBefore);
        }

        [TestCase(370f, ShortName)]
        [TestCase(300f, ShortName)]
        [TestCase(370f, LongName)]
        [TestCase(260f, LongName)]
        public void ANarrowRowKeepsItsNamesAndASquareDropField(float width, string name)
        {
            var window = Open(width);
            try
            {
                var row = Bind(window, name, null);
                var label = row.Q<Label>(className: "mxh-row__name");
                float whole = label.MeasureTextSize(name, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                float twelve = label.MeasureTextSize(name.Substring(0, 12), 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                Assert.That(label.layout.width, Is.GreaterThanOrEqualTo(name == ShortName ? whole - 0.5f : twelve), "the name is readable");
                var uploaded = row.Q<Label>(className: "mxh-avatar__name");
                Assert.That(uploaded.layout.width, Is.GreaterThanOrEqualTo(uploaded.MeasureTextSize("Orbiters", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x - 0.5f), "its name on VRChat is whole");
                var drop = row.Q(className: "mxh-drop");
                Assert.That(drop.layout.width, Is.EqualTo(drop.layout.height).Within(0.5f), "the drop field is a square");
                Assert.That(drop.layout.width, Is.InRange(MixerHierarchyWindow.SmallSquare, MixerHierarchyWindow.AvatarPictureSize));
                Assert.That(drop.Q<Label>().resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "without its words");
                Assert.That(drop.tooltip, Does.Contain("Drop clothing"));
                AssertNothingRunsOver(row);
            }
            finally { window.Close(); }
        }

        [Test]
        public void AWideRowShowsTheDropFieldsWordsAndEveryBadge()
        {
            var window = Open(700f);
            try
            {
                var row = Bind(window, LongName, null);
                var drop = row.Q(className: "mxh-drop");
                Assert.That(drop.layout.width, Is.EqualTo(MixerHierarchyWindow.DropWide).Within(0.5f));
                Assert.That(drop.Q<Label>().resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(row.Q(className: "mxh-badge--prefab").resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
                AssertNothingRunsOver(row);
            }
            finally { window.Close(); }
        }

        [Test]
        public void NothingRunsOverAtAnyWidthAndTheUpdateStays()
        {
            var updates = new[]
            {
                null,
                new AvatarObjectUpdate { Name = "Base", From = "1", To = "2" },
                new AvatarObjectUpdate { Name = "Base", From = "1", To = "2", Failed = true, Reason = "Blocked by another package" },
            };
            for (float width = 260f; width <= 700f; width += 40f)
            {
                var window = Open(width);
                try
                {
                    foreach (string name in new[] { "Rex", ShortName, LongName })
                        foreach (var update in updates)
                        {
                            var row = Bind(window, name, update);
                            AssertNothingRunsOver(row);
                            if (update != null) Assert.That(Shown(row.Q(className: "mxh-avatar__update"), row), Is.True, "the update's button shows at " + width);
                        }
                }
                finally { window.Close(); }
            }
        }

        [Test]
        public void ResizingTheWindowThereAndBackEndsWhereItBegan()
        {
            var window = Open(700f);
            try
            {
                var row = Bind(window, ShortName, null);
                var drop = row.Q(className: "mxh-drop");
                foreach (float width in new[] { 370f, 260f, 370f, 700f })
                {
                    window.position = new Rect(window.position.position, new Vector2(width, 600));
                    Repaint(window);
                    // The window may have read the scene again meanwhile, and the fixture is an avatar only in its model.
                    Reveal(window);
                    row = Bind(window, ShortName, null);
                    drop = row.Q(className: "mxh-drop");
                    Assert.That(row.layout.width, Is.EqualTo(width).Within(20f), "the row follows the window");
                    AssertNothingRunsOver(row);
                    float expected = width > 600f ? MixerHierarchyWindow.DropWide : width > 300f ? MixerHierarchyWindow.AvatarPictureSize : drop.layout.height;
                    Assert.That(drop.layout.width, Is.EqualTo(expected).Within(0.5f), "the drop field at " + width);
                }
                Assert.That(drop.Q<Label>().resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "its words are back");
                Assert.That(row.Q(className: "mxh-badge--prefab").resolvedStyle.visibility, Is.EqualTo(Visibility.Visible), "the badge is back");
            }
            finally { window.Close(); }
        }

        // ---- Helpers ---------------------------------------------------------------------------------------------

        private static void AssertNothingRunsOver(VisualElement row)
        {
            string at = " (" + row.layout.width + " wide, " + row.Q<Label>(className: "mxh-row__name").text + ")";
            var body = row.Q(className: "mxh-row__body");
            foreach (var line in new[] { row.Q(className: "mxh-row__line") }.Concat(body.Query(className: "mxh-avatar__line").ToList()))
            {
                float end = line.worldBound.xMin;
                foreach (var part in line.Children().Where(p => Shown(p, row) && p.resolvedStyle.position == Position.Relative && p.layout.width > 0f))
                {
                    Assert.That(part.worldBound.xMin, Is.GreaterThanOrEqualTo(end - 0.6f), part.GetClasses().Last() + " starts after what is before it" + at);
                    end = part.worldBound.xMax;
                }
                Assert.That(end, Is.LessThanOrEqualTo(body.worldBound.xMax + 0.6f), "the line ends inside the lines' room" + at);
            }
            Assert.That(row.Q(className: "mxh-drop").worldBound.xMin, Is.GreaterThanOrEqualTo(body.worldBound.xMax), "the drop field is beside the lines" + at);
            Assert.That(row.Q(className: "mxh-row__switches").worldBound.xMax, Is.LessThanOrEqualTo(row.worldBound.xMax + 0.6f), "the switches are inside the row" + at);
        }

        private static bool Shown(VisualElement part, VisualElement row)
        {
            for (var e = part; e != row; e = e.parent)
                if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden) return false;
            return true;
        }

        private MixerHierarchyWindow Open(float width)
        {
            var window = ScriptableObject.CreateInstance<MixerHierarchyWindow>();
            window.position = new Rect(-32000, -32000, width, 600);
            var showMode = typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode");
            typeof(EditorWindow).GetMethod("ShowPopupWithMode", Flags).Invoke(window, new[] { System.Enum.Parse(showMode, "PopupMenu"), false });
            Repaint(window);
            typeof(MixerHierarchyWindow).GetMethod("Tick", Flags).Invoke(window, null);
            typeof(MixerHierarchyWindow).GetMethod("RebuildNow", Flags).Invoke(window, null);
            Reveal(window);
            return window;
        }

        private void Reveal(MixerHierarchyWindow window)
        {
            var list = (VirtualList)typeof(MixerHierarchyWindow).GetField("list", Flags).GetValue(window);
            list.SetFirst(list.First + list.TopOf(Model(window).IndexOf(root.GetInstanceID())) / list.RowHeight);
            Repaint(window);
        }

        // The fixture's row as an avatar's with these facts, bound and laid out.
        private VisualElement Bind(MixerHierarchyWindow window, string name, AvatarObjectUpdate update)
        {
            var model = Model(window);
            var row = model[model.IndexOf(root.GetInstanceID())];
            row.Name = name;
            row.VrchatAvatar = row.PrefabInstance = row.PrefabRoot = true;
            row.DropTool = new DropTool();
            row.Update = update;
            typeof(MixerHierarchyWindow).GetMethod("RefreshRows", Flags).Invoke(window, null);
            Repaint(window);
            Assert.That(window.rootVisualElement.panel.visualTree.layout.width, Is.GreaterThan(0f));
            return RowOf(window, name);
        }

        private static VisualElement RowOf(MixerHierarchyWindow window, string name)
        {
            var shown = window.rootVisualElement.Query<Label>(className: "mxh-row__name").ToList()
                .Where(l => { for (VisualElement e = l; e != null; e = e.parent) if (e.resolvedStyle.display == DisplayStyle.None) return false; return true; }).ToList();
            var label = shown.FirstOrDefault(l => l.text == name);
            Assert.That(label, Is.Not.Null, name + " is not among the rows shown: " + string.Join(", ", shown.Select(l => l.text)));
            for (VisualElement e = label; e != null; e = e.parent) if (e.ClassListContains("mxh-row--avatar")) return e;
            throw new AssertionException(name + "'s row is not an avatar's");
        }

        private static HierarchyModel Model(MixerHierarchyWindow window) => (HierarchyModel)typeof(MixerHierarchyWindow).GetField("model", Flags).GetValue(window);

        private static void Repaint(EditorWindow window) => typeof(EditorWindow).GetMethod("RepaintImmediately", Flags).Invoke(window, null);
    }
}
