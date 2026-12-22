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
    /// Keys: with nothing focused inside the window (what had the focus was hidden or removed), UIToolkit hands keys to the
    /// panel's root, which sits above the window's root element (handlers there never heard F2 or Ctrl+D), and Unity's Edit
    /// commands to nothing at all (Copy, Cut and Paste, answered as commands only, were lost).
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
        public void CtrlDDuplicatesWithNothingFocusedInTheWindow()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = a;
                Repaint(window);
                window.Focus();
                Keystroke(window, KeyCode.D, EventModifiers.Control);
                Assert.That(root.transform.childCount, Is.EqualTo(3), "Ctrl+D duplicated the selected object");
            }
            finally { window.Close(); }
        }

        // Copy one object, click another, paste: every step a click or a keystroke, as the user does it.
        [Test]
        public void CtrlCAClickAndCtrlVPasteBesideTheClickedObjectAndCtrlShiftVInside()
        {
            var inner = new GameObject("Cause inner"); inner.transform.SetParent(b.transform, false);
            var window = OpenShowing();
            try
            {
                window.Focus();
                Click(window, "Cause A");
                Keystroke(window, KeyCode.C, EventModifiers.Control);
                Click(window, "Cause B");
                Keystroke(window, KeyCode.V, EventModifiers.Control);
                Assert.That(root.transform.childCount, Is.EqualTo(3), "Ctrl+V pasted beside the clicked object");
                var pasted = Selection.activeGameObject;
                Assert.That(pasted != a && pasted.transform.parent == root.transform && pasted.name.StartsWith("Cause A"), Is.True, "the copy is selected");
                Undo.PerformUndo();
                Assert.That(root.transform.childCount, Is.EqualTo(2), "one Undo");

                Click(window, "Cause B");
                Keystroke(window, KeyCode.V, EventModifiers.Control | EventModifiers.Shift);
                Assert.That(b.transform.childCount, Is.EqualTo(2), "Ctrl+Shift+V pasted inside the clicked object");
                Assert.That(Selection.activeGameObject.name + " in " + Selection.activeGameObject.transform.parent.name, Is.EqualTo("Cause A in Cause B"));
            }
            finally { window.Close(); }
        }

        [Test]
        public void CtrlXAClickAndCtrlVMoveTheObject()
        {
            var inner = new GameObject("Cause inner"); inner.transform.SetParent(b.transform, false);
            var window = OpenShowing();
            try
            {
                window.Focus();
                Click(window, "Cause A");
                Keystroke(window, KeyCode.X, EventModifiers.Control);
                Click(window, "Cause B");
                Keystroke(window, KeyCode.V, EventModifiers.Control | EventModifiers.Shift);
                Assert.That(a.transform.parent, Is.SameAs(b.transform), "the cut object itself went inside the clicked one");
                Assert.That(root.transform.childCount, Is.EqualTo(1));
                Assert.That(Selection.activeGameObject, Is.SameAs(a));
                Undo.PerformUndo();
                Assert.That(a.transform.parent, Is.SameAs(root.transform), "one Undo");
            }
            finally { window.Close(); }
        }

        [Test]
        public void APastedPrefabInstanceStaysOneAlsoInAnotherSceneAndAtTheRoot()
        {
            string folder = System.IO.Path.GetDirectoryName(scene.path).Replace('\\', '/');
            var source = new GameObject("Cause prefab");
            source.transform.SetParent(root.transform, false);
            var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(source, folder + "/Cause prefab.prefab", InteractionMode.AutomatedAction);
            var other = FixtureScene.Open("MixerCauseOther");
            var window = OpenShowing();
            try
            {
                var there = new GameObject("Cause there");
                SceneManager.MoveGameObjectToScene(there, other.Scene);
                window.Focus();
                // Rows below the ones scrolled to: selected without a click.
                Selection.activeGameObject = source;
                Keystroke(window, KeyCode.C, EventModifiers.Control);
                Selection.activeGameObject = there;
                Keystroke(window, KeyCode.V, EventModifiers.Control);
                var pasted = Selection.activeGameObject;
                Assert.That(pasted != there && pasted != source && pasted.scene == other.Scene && pasted.transform.parent == null, Is.True, "beside the object selected in the other scene");
                Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(pasted), Is.SameAs(prefab), "still an instance of its prefab");

                Selection.objects = new Object[0];
                Keystroke(window, KeyCode.V, EventModifiers.Control);
                pasted = Selection.activeGameObject;
                Assert.That(pasted != null && pasted.scene == scene && pasted.transform.parent == null, Is.True, "with nothing selected: the active scene's root");
                Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(pasted), Is.SameAs(prefab));
            }
            finally { window.Close(); other.Close(); }
        }

        [Test]
        public void DeleteRemovesTheObjectWithNothingFocusedInTheWindow()
        {
            var window = OpenShowing();
            try
            {
                window.Focus();
                Click(window, "Cause A");
                Keystroke(window, KeyCode.Delete, EventModifiers.None);
                Assert.That(a == null, Is.True);
                Undo.PerformUndo();
                Assert.That(root.transform.childCount, Is.EqualTo(2), "one Undo");
            }
            finally { window.Close(); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ATextFieldKeepsItsOwnCopyCutAndPaste(bool rename)
        {
            string before = EditorGUIUtility.systemCopyBuffer;
            var window = OpenShowing();
            try
            {
                window.Focus();
                Selection.activeGameObject = a;
                TextField field;
                if (rename)
                {
                    window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.F2 });
                    Repaint(window);
                    field = window.rootVisualElement.Query<TextField>(className: "mxh-row__rename").ToList().Single(f => f.resolvedStyle.display != DisplayStyle.None);
                }
                else field = window.rootVisualElement.Q<TextField>(className: "mxh-search");
                TextKeys.Check(window, field);
                Assert.That(root.transform.childCount, Is.EqualTo(2), "no object was cut or pasted");
                Assert.That(UnityClipboard.IsCut(a), Is.False);
            }
            finally { window.Close(); EditorGUIUtility.systemCopyBuffer = before; }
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

        private static void Click(MixerHierarchyWindow window, string name)
        {
            typeof(MixerHierarchyWindow).GetMethod("Tick", Flags).Invoke(window, null);
            typeof(MixerHierarchyWindow).GetMethod("RebuildNow", Flags).Invoke(window, null);
            Repaint(window);
            var at = Row(window, name).worldBound.center;
            window.SendEvent(new Event { type = EventType.MouseDown, mousePosition = at, button = 0, clickCount = 1 });
            window.SendEvent(new Event { type = EventType.MouseUp, mousePosition = at, button = 0, clickCount = 1 });
        }

        // A keystroke to a window with nothing focused inside (its focused element was hidden or removed), by the editor's own
        // route: the window first; only a key it does not use goes on to the Shortcut Manager, which may turn it into a
        // menu command (Edit > Copy) sent to the focused window.
        private static void Keystroke(EditorWindow window, KeyCode key, EventModifiers modifiers)
        {
            window.rootVisualElement.panel.focusController.focusedElement?.Blur();
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = key, modifiers = modifiers });
        }

        private static void Repaint(EditorWindow window) => typeof(EditorWindow).GetMethod("RepaintImmediately", Flags).Invoke(window, null);

        private static VisualElement Row(MixerHierarchyWindow window, string name) => window.rootVisualElement.Query(className: "mxh-row").ToList()
            .Where(r => r.resolvedStyle.display != DisplayStyle.None && r.layout.y >= 0)
            .FirstOrDefault(r => r.Q<Label>(className: "mxh-row__name")?.text == name);
    }
}
