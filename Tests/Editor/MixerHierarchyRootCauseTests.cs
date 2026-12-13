using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// The two causes behind "the Hierarchy's reflexes do not work in Mixer", each as the editor delivers it. Only what
    /// every Mixer version has is used, so the same tests show the faults on a version without the fix.
    /// <para>
    /// Keys: with nothing focused inside the window (it was focused from its tab, a rename just ended, the search field
    /// let go), UIToolkit hands keys and Unity's Edit commands to the panel's root, which sits above the window's root
    /// element: handlers there never heard F2, Ctrl+C, Ctrl+V or Ctrl+D.
    /// </para>
    /// <para>
    /// Drags: a press on a row selected it at once, so dragging a row into an Inspector field first switched the
    /// Inspector to that row.
    /// </para>
    /// </summary>
    public sealed class MixerHierarchyRootCauseTests
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private Scene scene, activeBefore;
        private FixtureScene fixture;
        private GameObject root, a, b;
        private Object[] selectionBefore;

        [SetUp]
        public void SetUp()
        {
            selectionBefore = Selection.objects;
            activeBefore = SceneManager.GetActiveScene();
            fixture = FixtureScene.Open("MixerCauseFixture");
            scene = fixture.Scene;
            SceneManager.SetActiveScene(scene);
            root = new GameObject("CauseFixture");
            a = new GameObject("Cause A"); a.transform.SetParent(root.transform, false);
            b = new GameObject("Cause B"); b.transform.SetParent(root.transform, false);
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = selectionBefore;
            fixture?.Close();
            fixture = null;
            if (activeBefore.IsValid() && activeBefore.isLoaded && SceneManager.GetActiveScene() != activeBefore) SceneManager.SetActiveScene(activeBefore);
        }

        [Test]
        public void EditCommandsReachTheWindowWithNothingFocusedInIt()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = a;
                Repaint(window);
                window.Focus();
                var panel = window.rootVisualElement.panel;
                panel.focusController.focusedElement?.Blur();
                Assert.That(panel.focusController.focusedElement, Is.Null);
                // The window gains the focus with nothing focused inside it, as when its tab is clicked after it opened.
                typeof(MixerHierarchyWindow).GetMethod("OnFocus", Flags)?.Invoke(window, null);
                // Ctrl+D as the editor handles a real keystroke: Unity's Shortcut Manager first (Edit > Duplicate for the
                // focused window), then the window itself when no shortcut used the key.
                Keystroke(window, KeyCode.D, EventModifiers.Control);
                Assert.That(root.transform.childCount, Is.EqualTo(3), "Ctrl+D duplicated the selected object");
            }
            finally { window.Close(); }
        }

        [Test]
        public void F2RenamesWithNothingFocusedInTheWindow()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = b;
                Repaint(window);
                var panel = window.rootVisualElement.panel;
                panel.focusController.focusedElement?.Blur();
                // F2 has no binding in Unity's Shortcut Manager: it reaches the focused window as a key.
                window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.F2 });
                Repaint(window);
                var field = window.rootVisualElement.Query<TextField>(className: "mxh-row__rename").ToList()
                    .SingleOrDefault(f => f.resolvedStyle.display != DisplayStyle.None && Row(window, "Cause B")?.Contains(f) == true);
                Assert.That(field, Is.Not.Null, "F2 opened the selected row's name for typing");
                Assert.That(field.value, Is.EqualTo("Cause B"));
            }
            finally { window.Close(); }
        }

        [Test]
        public void APressOnAnUnselectedRowLeavesTheSelectionUntilTheRelease()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = b;
                var row = Row(window, "Cause A");
                var down = new Event { type = EventType.MouseDown, mousePosition = row.worldBound.center, button = 0, clickCount = 1 };
                using (var evt = PointerDownEvent.GetPooled(down)) { evt.target = row; window.rootVisualElement.panel.visualTree.SendEvent(evt); }
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { b }), "a press (which a drag into an Inspector field begins with) keeps the Inspector's object");
                var up = new Event { type = EventType.MouseUp, mousePosition = row.worldBound.center, button = 0, clickCount = 1 };
                using (var evt = PointerUpEvent.GetPooled(up)) { evt.target = row; window.rootVisualElement.panel.visualTree.SendEvent(evt); }
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { a }), "the release of a click selects the row");
            }
            finally { window.Close(); }
        }

        private MixerHierarchyWindow OpenShowing()
        {
            var window = ScriptableObject.CreateInstance<MixerHierarchyWindow>();
            window.position = new Rect(-32000, -32000, 420, 600);
            var show = typeof(EditorWindow).GetMethod("ShowPopupWithMode", Flags);
            var showMode = typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode");
            show.Invoke(window, new object[] { System.Enum.Parse(showMode, "PopupMenu"), false });
            Repaint(window);
            window.RevealObject(a);
            typeof(MixerHierarchyWindow).GetMethod("Tick", Flags).Invoke(window, null);
            typeof(MixerHierarchyWindow).GetMethod("RebuildNow", Flags).Invoke(window, null);
            var list = (Orbiters.Toolkit.Editor.VirtualList)typeof(MixerHierarchyWindow).GetField("list", Flags).GetValue(window);
            var model = (HierarchyModel)typeof(MixerHierarchyWindow).GetField("model", Flags).GetValue(window);
            list.SetFirst(list.First + list.TopOf(model.IndexOf(root.GetInstanceID())) / list.RowHeight);
            Repaint(window);
            return window;
        }

        // A keystroke as the editor delivers it: the Shortcut Manager may turn it into a menu command for the focused
        // window; a key it leaves is then sent to that window.
        private static void Keystroke(EditorWindow window, KeyCode key, EventModifiers modifiers)
        {
            var down = new Event { type = EventType.KeyDown, keyCode = key, modifiers = modifiers };
            var integration = typeof(EditorWindow).Assembly.GetType("UnityEditor.ShortcutManagement.ShortcutIntegration");
            var all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            var controller = integration.GetProperty("instance", all).GetValue(null);
            controller.GetType().GetMethod("HandleKeyEvent", all).Invoke(controller, new object[] { down });
            if (down.type != EventType.Used) window.SendEvent(new Event { type = EventType.KeyDown, keyCode = key, modifiers = modifiers });
        }

        private static void Repaint(EditorWindow window) => typeof(EditorWindow).GetMethod("RepaintImmediately", Flags).Invoke(window, null);

        private static VisualElement Row(MixerHierarchyWindow window, string name) => window.rootVisualElement.Query(className: "mxh-row").ToList()
            .Where(r => r.resolvedStyle.display != DisplayStyle.None && r.layout.y >= 0)
            .FirstOrDefault(r => r.Q<Label>(className: "mxh-row__name")?.text == name);
    }
}
