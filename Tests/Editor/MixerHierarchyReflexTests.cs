using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// The Mixer Hierarchy answers the reflexes of Unity's Hierarchy: a press selects only on release (so a row dragged
    /// into an Inspector field leaves the Inspector as it is), Unity's Edit commands (and so their shortcuts) go through
    /// Unity's own routines, and a component's icon switches the component. The fixture lives in an untitled scene of its
    /// own, removed afterwards; the window is a popup far off screen.
    /// </summary>
    public sealed class MixerHierarchyReflexTests
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private Scene scene, activeBefore;
        private FixtureScene fixture;
        private GameObject root, a, b, c;
        private Object[] selectionBefore;
        private System.Action<Object[], string> dragBefore;
        private readonly List<Object[]> dragged = new List<Object[]>();

        [SetUp]
        public void SetUp()
        {
            selectionBefore = Selection.objects;
            activeBefore = SceneManager.GetActiveScene();
            fixture = FixtureScene.Open("MixerReflexFixture");
            scene = fixture.Scene;
            SceneManager.SetActiveScene(scene);
            root = new GameObject("ReflexFixture");
            a = new GameObject("Reflex A"); a.transform.SetParent(root.transform, false);
            b = new GameObject("Reflex B"); b.transform.SetParent(root.transform, false);
            c = new GameObject("Reflex C"); c.transform.SetParent(root.transform, false);
            a.AddComponent<Light>();
            b.AddComponent<Light>();
            dragBefore = MixerHierarchyWindow.StartUnityDrag;
            dragged.Clear();
            MixerHierarchyWindow.StartUnityDrag = (objects, title) => dragged.Add(objects);
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            MixerHierarchyWindow.StartUnityDrag = dragBefore;
            UnityClipboard.ForgetCut();
            Selection.objects = selectionBefore;
            fixture?.Close();
            fixture = null;
            if (activeBefore.IsValid() && activeBefore.isLoaded && SceneManager.GetActiveScene() != activeBefore) SceneManager.SetActiveScene(activeBefore);
        }

        // ---- Selection on release, drags that leave the selection ---------------------------------------------------

        [Test]
        public void APressSelectsAtTheReleaseAsUnitysHierarchy()
        {
            var ids = new List<int> { 1, 2, 3 };
            Assert.That(HierarchyPress.Selection(2, new[] { 1 }, null, false, false, keepSelection: true), Is.EqualTo(new[] { 2 }), "a plain press on an unselected row: it alone");
            Assert.That(HierarchyPress.Selection(2, new[] { 1, 2 }, null, false, false, keepSelection: true), Is.EqualTo(new[] { 1, 2 }), "a press on a selected row keeps the selection (a drag of all of it may follow)");
            Assert.That(HierarchyPress.Selection(2, new[] { 1, 2 }, null, false, false, keepSelection: false), Is.EqualTo(new[] { 2 }), "the release without a drag selects it alone");
            Assert.That(HierarchyPress.Selection(3, new[] { 1 }, null, false, true, keepSelection: false), Is.EqualTo(new[] { 1, 3 }), "Ctrl adds");
            Assert.That(HierarchyPress.Selection(1, new[] { 1, 3 }, null, false, true, keepSelection: false), Is.EqualTo(new[] { 3 }), "Ctrl removes");
            Assert.That(HierarchyPress.Selection(3, new[] { 1 }, ids, true, false, keepSelection: false), Is.EqualTo(ids), "Shift selects the range");
            Assert.That(HierarchyPress.Dragged(3, new[] { 1, 2 }, null, false, false), Is.EqualTo(new[] { 3 }), "an unselected row drags alone");
            Assert.That(HierarchyPress.Dragged(2, new[] { 1, 2 }, null, false, false), Is.EqualTo(new[] { 1, 2 }), "a selected row drags the selection");
            Assert.That(HierarchyPress.Dragged(3, new[] { 1 }, null, false, true), Is.EqualTo(new[] { 1, 3 }), "Ctrl+drag of an unselected row drags it with the selection");
            Assert.That(HierarchyPress.Dragged(1, new[] { 1, 2 }, null, false, true), Is.EqualTo(new[] { 1 }), "Ctrl+drag of a selected row (which the click would remove) drags it alone");
        }

        [Test]
        public void DraggingAnUnselectedRowLeavesTheSelectionAndTheInspectorAlone()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = c;
                var row = Row(window, "Reflex A");
                Press(window, row);
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { c }), "the press changes nothing");
                Move(window, row, new Vector2(0f, 12f));
                Assert.That(dragged.Count, Is.EqualTo(1), "moving past the threshold starts Unity's drag");
                Assert.That(dragged[0], Is.EqualTo(new Object[] { a }), "the drag carries the pressed row only");
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { c }), "the selection (and so the Inspector) is still the edited object");
                Release(window, Row(window, "Reflex A"));
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { c }), "a release after a drag selects nothing");
                Assert.That(window.PressedId, Is.EqualTo(0));
            }
            finally { window.Close(); }
        }

        [Test]
        public void DraggingOneOfSeveralSelectedRowsDragsThemAllAndAClickSelectsItAlone()
        {
            var window = OpenShowing();
            try
            {
                Selection.objects = new Object[] { a, b };
                var row = Row(window, "Reflex B");
                Press(window, row);
                Move(window, row, new Vector2(0f, 12f));
                Assert.That(dragged.Single().OrderBy(o => o.name), Is.EqualTo(new Object[] { a, b }), "both selected rows are dragged");
                Assert.That(Selection.objects.Length, Is.EqualTo(2));
                Release(window, Row(window, "Reflex B"));
                dragged.Clear();

                Press(window, Row(window, "Reflex B"));
                Assert.That(Selection.objects.Length, Is.EqualTo(2), "a press keeps the selection");
                Release(window, Row(window, "Reflex B"));
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { b }), "a click without a drag selects that row alone");
                Assert.That(dragged, Is.Empty);
            }
            finally { window.Close(); }
        }

        [Test]
        public void CtrlAndShiftClicksSelectOnRelease()
        {
            var window = OpenShowing();
            try
            {
                Click(window, Row(window, "Reflex A"));
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { a }));
                Press(window, Row(window, "Reflex C"), EventModifiers.Control);
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { a }), "Ctrl+press waits too");
                Release(window, Row(window, "Reflex C"), EventModifiers.Control);
                Assert.That(Selection.objects.OrderBy(o => o.name), Is.EqualTo(new Object[] { a, c }), "Ctrl+click adds");
                Click(window, Row(window, "Reflex A"));
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { a }), "a click on one of several selected rows selects it alone");
                Press(window, Row(window, "Reflex C"), EventModifiers.Shift);
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { a }), "Shift+press waits too");
                Release(window, Row(window, "Reflex C"), EventModifiers.Shift);
                Assert.That(Selection.objects.OrderBy(o => o.name), Is.EqualTo(new Object[] { a, b, c }), "Shift+click selects the range");
            }
            finally { window.Close(); }
        }

        [Test]
        public void AReleaseOverAnotherRowSelectsNothing()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = c;
                Press(window, Row(window, "Reflex A"));
                Release(window, Row(window, "Reflex B"));
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { c }), "as Unity: only a release over the pressed row is a click");
            }
            finally { window.Close(); }
        }

        // ---- Unity's Edit commands ------------------------------------------------------------------------------------

        [Test]
        public void UnitysClipboardRoutinesAreFound()
        {
            Assert.That(UnityClipboard.Available, Is.True, "ClipboardUtility and CutBoard, which Unity's Hierarchy calls, exist in this Unity");
        }

        [Test]
        public void EveryEditCommandIsValidatedAndRun()
        {
            var window = OpenShowing();
            try
            {
                foreach (string name in MixerHierarchyWindow.Commands)
                {
                    // Commands that change the scene run in the tests below; here each one is answered.
                    if (name == "Delete" || name == "SoftDelete" || name == "Duplicate" || name == "Paste" || name == "PasteAsChild" || name == "Cut" || name.StartsWith("Frame")) continue;
                    Selection.activeGameObject = a;
                    Assert.That(window.RunCommand(name), Is.True, name + " is answered");
                }
                Assert.That(window.RunCommand("NotACommand"), Is.False);
                Selection.activeGameObject = a;
                window.RunCommand("SelectChildren");
                Assert.That(Selection.activeGameObject, Is.SameAs(a));
                Selection.activeGameObject = root;
                window.RunCommand("SelectChildren");
                Assert.That(Selection.objects.Length, Is.EqualTo(4), "Select Children: the object and everything under it");
                window.RunCommand("DeselectAll");
                Assert.That(Selection.objects, Is.Empty);
            }
            finally { window.Close(); }
        }

        [Test]
        public void TheRenameCommandStartsAnInlineRenameAndEnterApplies()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = b;
                Assert.That(window.RunCommand("Rename"), Is.True, "F2 arrives as Unity's Edit > Rename command");
                Repaint(window);
                var field = window.rootVisualElement.Query<TextField>(className: "mxh-row__rename").ToList().Single(f => f.resolvedStyle.display != DisplayStyle.None);
                Assert.That(field.value, Is.EqualTo("Reflex B"), "the field opens on the row with the name");
                field.value = "Renamed B";
                var input = field.Q(TextField.textInputUssName);
                using (var evt = KeyDownEvent.GetPooled('\0', KeyCode.Return, EventModifiers.None)) { evt.target = input; input.SendEvent(evt); }
                Assert.That(b.name, Is.EqualTo("Renamed B"), "Enter applies");
                Undo.PerformUndo();
                Assert.That(b.name, Is.EqualTo("Reflex B"), "one Undo puts the name back");
            }
            finally { window.Close(); }
        }

        [Test]
        public void EscapeCancelsARenameAndCommandsWaitWhileItIsOpen()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = b;
                window.RunCommand("Rename");
                Repaint(window);
                var field = window.rootVisualElement.Query<TextField>(className: "mxh-row__rename").ToList().Single(f => f.resolvedStyle.display != DisplayStyle.None);
                // Ctrl+D while typing: the text field's, not a duplicate of the object.
                int before = root.transform.childCount;
                using (var evt = ExecuteCommandEvent.GetPooled("Duplicate")) { evt.target = field.Q(TextField.textInputUssName); window.rootVisualElement.panel.visualTree.SendEvent(evt); }
                Assert.That(root.transform.childCount, Is.EqualTo(before), "no object is duplicated while a name is typed");
                field.value = "Not kept";
                var input = field.Q(TextField.textInputUssName);
                using (var evt = KeyDownEvent.GetPooled('\0', KeyCode.Escape, EventModifiers.None)) { evt.target = input; input.SendEvent(evt); }
                Assert.That(b.name, Is.EqualTo("Reflex B"), "Escape keeps the name");
            }
            finally { window.Close(); }
        }

        [Test]
        public void CopyPasteDuplicateAndDeleteGoThroughUnityWithOneUndoEach()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = a;
                window.RunCommand("Copy");
                Undo.IncrementCurrentGroup();
                window.RunCommand("Paste");
                Assert.That(root.transform.Cast<Transform>().Count(t => t.name.StartsWith("Reflex A")), Is.EqualTo(2), "Paste makes a copy beside it");
                Undo.PerformUndo();
                Assert.That(root.transform.Cast<Transform>().Count(t => t.name.StartsWith("Reflex A")), Is.EqualTo(1), "one Undo takes the copy away");

                Selection.activeGameObject = a;
                Undo.IncrementCurrentGroup();
                window.RunCommand("Duplicate");
                Assert.That(root.transform.Cast<Transform>().Count(t => t.name.StartsWith("Reflex A")), Is.EqualTo(2), "Duplicate makes a copy beside it");
                Assert.That(Selection.activeGameObject, Is.Not.SameAs(a), "the copy is selected, as Unity does");
                Undo.PerformUndo();
                Assert.That(root.transform.Cast<Transform>().Count(t => t.name.StartsWith("Reflex A")), Is.EqualTo(1));

                Selection.activeGameObject = a;
                window.RunCommand("Copy");
                Selection.activeGameObject = c;
                Undo.IncrementCurrentGroup();
                Assert.That(UnityClipboard.CanPasteAsChild(), Is.True);
                window.RunCommand("PasteAsChild");
                Assert.That(c.transform.childCount, Is.EqualTo(1), "Paste as Child goes under the selected object");
                Undo.PerformUndo();
                Assert.That(c.transform.childCount, Is.EqualTo(0));

                Selection.objects = new Object[] { a, b };
                Undo.IncrementCurrentGroup();
                window.RunCommand("SoftDelete");
                Assert.That(a == null && b == null, Is.True, "Delete removes the selection");
                Undo.PerformUndo();
                Assert.That(root.transform.Cast<Transform>().Select(t => t.name), Is.EquivalentTo(new[] { "Reflex A", "Reflex B", "Reflex C" }), "one Undo brings both back");
            }
            finally { window.Close(); }
        }

        [Test]
        public void ACutInMixerIsMovedByUnitysOwnPaste()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = a;
                window.RunCommand("Cut");
                Assert.That(UnityClipboard.HasCut && UnityClipboard.IsCut(a), Is.True);
                Selection.activeGameObject = c;
                Undo.IncrementCurrentGroup();
                // What Unity's Hierarchy runs for Paste as Child.
                UnityClipboard.PasteAsChild();
                Assert.That(a.transform.parent, Is.SameAs(c.transform), "moved, not copied: the same object");
                Assert.That(root.GetComponentsInChildren<Transform>(true).Count(t => t.name == "Reflex A"), Is.EqualTo(1));
            }
            finally { window.Close(); }
        }

        [Test]
        public void ADropOnARowMovesTheDraggedObjectsAndSelectsThemAsUnitysHierarchy()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = b;
                var row = Row(window, "Reflex A");
                Press(window, row);
                Move(window, row, new Vector2(0f, 12f));
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { b }), "the drag leaves the selection");
                // What Unity's drag holds while it goes on (StartUnityDrag is replaced here: no system drag in a test).
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = dragged.Single();
                var target = Row(window, "Reflex C");
                var at = target.worldBound.center;
                using (var evt = DragUpdatedEvent.GetPooled(new Event { type = EventType.DragUpdated, mousePosition = at })) Send(window, target, evt);
                using (var evt = DragPerformEvent.GetPooled(new Event { type = EventType.DragPerform, mousePosition = at })) Send(window, target, evt);
                Assert.That(a.transform.parent, Is.SameAs(c.transform), "dropped onto Reflex C: under it");
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { a }), "the moved object is selected after the drop, as Unity's Hierarchy does");
                Undo.PerformUndo();
                Assert.That(a.transform.parent, Is.SameAs(root.transform), "one Undo puts it back");
            }
            finally { DragAndDrop.PrepareStartDrag(); window.Close(); }
        }

        [UnityTest]
        public IEnumerator AnObjectMadeByUnitysGameObjectMenuOpensItsRenameAsUnitysHierarchy()
        {
            Assume.That(MixerHierarchyWindow.RenamesNewObjects, Is.True, "Unity's setting to rename new objects is on");
            Assume.That(MixerHierarchyWindow.UnityHierarchyOpen(), Is.False, "no Unity Hierarchy open (it would rename them itself)");
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = c;
                Assert.That(EditorApplication.ExecuteMenuItem("GameObject/Create Empty Child"), Is.True);
                var made = Selection.activeGameObject;
                Assert.That(made.transform.parent, Is.SameAs(c.transform));
                for (int i = 0; i < 10; i++) { yield return null; Tick(window); }
                Repaint(window);
                var field = window.rootVisualElement.Query<TextField>(className: "mxh-row__rename").ToList().SingleOrDefault(f => f.resolvedStyle.display != DisplayStyle.None);
                Assert.That(field, Is.Not.Null, "the new object's name opens for typing");
                Assert.That(field.value, Is.EqualTo(made.name));
                field.value = "Typed name";
                var input = field.Q(TextField.textInputUssName);
                using (var evt = KeyDownEvent.GetPooled('\0', KeyCode.Return, EventModifiers.None)) { evt.target = input; input.SendEvent(evt); }
                Assert.That(made.name, Is.EqualTo("Typed name"));

                // Objects made otherwise (a duplicate) open nothing.
                Selection.activeGameObject = a;
                window.RunCommand("Duplicate");
                for (int i = 0; i < 10; i++) { yield return null; Tick(window); }
                Repaint(window);
                // Pooled rows off screen keep their last look: only shown rows count.
                var open = window.rootVisualElement.Query<TextField>(className: "mxh-row__rename").ToList()
                    .Where(f => f.resolvedStyle.display != DisplayStyle.None)
                    .Where(f => { var row = Row(window, f); return row != null && row.resolvedStyle.display != DisplayStyle.None && row.layout.y >= 0; })
                    .Select(f => f.value).ToList();
                Assert.That(open, Is.Empty, "a duplicate is not renamed (undo step '" + Undo.GetCurrentGroupName() + "', selected " + Selection.activeGameObject?.name + ")");
            }
            finally { window.Close(); }
        }

        // ---- Component icons ------------------------------------------------------------------------------------------

        [Test]
        public void ComponentsWithAnEnabledStateSwitchOthersDoNot()
        {
            var renderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            renderer.transform.SetParent(root.transform, false);
            var lod = renderer.AddComponent<LODGroup>();
            var body = renderer.AddComponent<Rigidbody>();
            Assert.That(ComponentSwitch.CanSwitch(renderer.GetComponent<MeshRenderer>()), Is.True, "a Renderer (not a Behaviour)");
            Assert.That(ComponentSwitch.CanSwitch(renderer.GetComponent<BoxCollider>()), Is.True, "a Collider");
            Assert.That(ComponentSwitch.CanSwitch(lod), Is.True, "a LOD Group");
            Assert.That(ComponentSwitch.CanSwitch(a.GetComponent<Light>()), Is.True, "a Behaviour");
            Assert.That(ComponentSwitch.CanSwitch(renderer.transform), Is.False, "Transform");
            Assert.That(ComponentSwitch.CanSwitch(renderer.GetComponent<MeshFilter>()), Is.False, "a Mesh Filter has no state");
            Assert.That(ComponentSwitch.CanSwitch(body), Is.False, "a Rigidbody has no state");
            var (title, hint) = MixerHierarchyWindow.ComponentText(renderer.GetComponent<MeshFilter>());
            Assert.That(title, Is.EqualTo("Mesh Filter"));
            Assert.That(hint, Is.Null, "no click to promise");
            Assert.That(MixerHierarchyWindow.ComponentText(renderer.GetComponent<MeshRenderer>()).hint, Is.EqualTo("Click to disable"));
            renderer.GetComponent<MeshRenderer>().enabled = false;
            Assert.That(MixerHierarchyWindow.ComponentText(renderer.GetComponent<MeshRenderer>()).hint, Is.EqualTo("Click to enable"));
        }

        [Test]
        public void ASwitchIsOneUndoStepAndMarksTheSceneChanged()
        {
            var renderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            renderer.transform.SetParent(root.transform, false);
            var mesh = renderer.GetComponent<MeshRenderer>();
            var collider = renderer.GetComponent<BoxCollider>();
            var light = a.GetComponent<Light>();
            foreach (Component component in new Component[] { mesh, collider, light })
            {
                Undo.IncrementCurrentGroup();
                Assert.That(ComponentSwitch.Toggle(component, new GameObject[0]).Count, Is.EqualTo(1));
                Assert.That(EditorUtility.GetObjectEnabled(component), Is.EqualTo(0), component.GetType().Name + " is off");
                Assert.That(scene.isDirty, Is.True, "the scene is marked changed");
                Undo.PerformUndo();
                Assert.That(EditorUtility.GetObjectEnabled(component), Is.EqualTo(1), component.GetType().Name + ": one Undo switches it back");
                Undo.PerformRedo();
                Assert.That(EditorUtility.GetObjectEnabled(component), Is.EqualTo(0), "Redo switches it off again");
            }
        }

        [Test]
        public void AClickOnARowPartOfASelectionSwitchesTheSameComponentOnEverySelectedObject()
        {
            var lightA = a.GetComponent<Light>();
            var lightB = b.GetComponent<Light>();
            var outside = new GameObject("Outside"); outside.transform.SetParent(root.transform, false);
            var lightOutside = outside.AddComponent<Light>();
            Undo.IncrementCurrentGroup();
            var switched = ComponentSwitch.Toggle(lightA, new[] { a, b, c });
            Assert.That(switched, Is.EquivalentTo(new Component[] { lightA, lightB }), "the selected objects that have one; c has none");
            Assert.That(lightA.enabled || lightB.enabled, Is.False);
            Assert.That(lightOutside.enabled, Is.True, "an object outside the selection is left alone");
            Assert.That(MixerHierarchyWindow.ComponentText(lightA).hint, Is.EqualTo("Click to enable"));
            Undo.PerformUndo();
            Assert.That(lightA.enabled && lightB.enabled, Is.True, "one Undo for all of them");
            // A row outside the selection: only its own component.
            Assert.That(ComponentSwitch.Toggle(lightOutside, new[] { a, b }), Is.EqualTo(new Component[] { lightOutside }));
            // The clicked object's state decides for all: one on and one off both end off.
            lightB.enabled = false;
            ComponentSwitch.Toggle(lightA, new[] { a, b });
            Assert.That(lightA.enabled || lightB.enabled, Is.False, "the opposite of the clicked component's state, for every one");
        }

        [Test]
        public void ASwitchOnAPrefabInstanceIsAnOverride()
        {
            string path = "Assets/MixerReflexTestPrefab.prefab";
            var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            source.name = "Reflex prefab";
            var asset = PrefabUtility.SaveAsPrefabAsset(source, path);
            Object.DestroyImmediate(source);
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                var renderer = instance.GetComponent<MeshRenderer>();
                Undo.IncrementCurrentGroup();
                ComponentSwitch.Toggle(renderer, new GameObject[0]);
                var modifications = PrefabUtility.GetPropertyModifications(instance);
                Assert.That(modifications.Any(m => m.target == asset.GetComponent<MeshRenderer>() && m.propertyPath == "m_Enabled" && m.value == "0"), Is.True, "the instance records m_Enabled = 0 as an override");
                Assert.That(asset.GetComponent<MeshRenderer>().enabled, Is.True, "the prefab asset is untouched");
                Undo.PerformUndo();
                Assert.That(renderer.enabled, Is.True);
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }

        [UnityTest]
        public IEnumerator AClickOnAnIconSwitchesTheComponentShowsTheCrossAndNeverSelects()
        {
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = c;
                var icon = Icon(window, "Reflex A");
                Assert.That(icon, Is.Not.Null, "the light's icon shows");
                Assert.That(icon.ClassListContains("mxh-row__component--switch"), Is.True, "it can be switched (hand cursor)");
                Assert.That(icon.Q(className: "mxh-row__off").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "on: no cross");
                Press(window, icon);
                Release(window, icon);
                Assert.That(a.GetComponent<Light>().enabled, Is.False, "the click switched the light off");
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { c }), "the row was not selected");
                Assert.That(window.PressedId, Is.EqualTo(0), "no drag waits");
                Assert.That(window.Popover.Hint, Is.EqualTo("Click to enable"), "the popover tells the new state");
                Repaint(window);
                icon = Icon(window, "Reflex A");
                Assert.That(icon.Q(className: "mxh-row__off").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "off: the cross shows");

                // Undo and Redo while the popover is open: its text follows the rows bound again.
                Undo.PerformUndo();
                for (int i = 0; i < 10; i++) { yield return null; Tick(window); }
                Assert.That(a.GetComponent<Light>().enabled, Is.True);
                Assert.That(window.Popover.Hint, Is.EqualTo("Click to disable"), "the open popover follows the Undo");
                Press(window, Icon(window, "Reflex A"));
                Release(window, Icon(window, "Reflex A"));
                Assert.That(a.GetComponent<Light>().enabled, Is.False);
                Repaint(window);

                // Switched back elsewhere (the Inspector's checkbox writes the same property): the cross goes by itself.
                var serialized = new SerializedObject(a.GetComponent<Light>());
                serialized.FindProperty("m_Enabled").boolValue = true;
                serialized.ApplyModifiedProperties();
                for (int i = 0; i < 10; i++) { yield return null; Tick(window); }
                Repaint(window);
                Assert.That(Icon(window, "Reflex A").Q(className: "mxh-row__off").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "the icon follows a change made elsewhere");

                // Undo of a switch made here: the cross comes back.
                Press(window, Icon(window, "Reflex A"));
                Undo.PerformUndo();
                for (int i = 0; i < 10; i++) { yield return null; Tick(window); }
                Repaint(window);
                Assert.That(a.GetComponent<Light>().enabled, Is.True);
                Assert.That(Icon(window, "Reflex A").Q(className: "mxh-row__off").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            }
            finally { window.Close(); }
        }

        [Test]
        public void AnIconWithoutAStateShowsItsNameOnly()
        {
            var body = a.AddComponent<Rigidbody>();
            var window = OpenShowing();
            try
            {
                Selection.activeGameObject = c;
                var icons = Row(window, "Reflex A").Query(className: "mxh-row__component").ToList().Where(i => i.resolvedStyle.display != DisplayStyle.None).ToList();
                Assert.That(icons.Count, Is.EqualTo(2), "Light and Rigidbody");
                var rigidbodyIcon = icons[1];
                Assert.That(rigidbodyIcon.ClassListContains("mxh-row__component--switch"), Is.False, "no hand cursor");
                Press(window, rigidbodyIcon);
                Assert.That(Selection.objects, Is.EqualTo(new Object[] { c }), "a press on it still selects nothing");
                Assert.That(window.Popover.Title, Is.EqualTo("Rigidbody"));
                Assert.That(window.Popover.Hint, Is.Empty, "no click to promise");
            }
            finally { window.Close(); }
        }

        [Test]
        public void IconsPastFourCollapseIntoACount()
        {
            a.AddComponent<AudioSource>();
            a.AddComponent<Rigidbody>();
            a.AddComponent<BoxCollider>();
            a.AddComponent<SphereCollider>();
            a.AddComponent<AudioListener>();
            var window = OpenShowing();
            try
            {
                var more = Row(window, "Reflex A").Q<Label>(className: "mxh-row__more");
                Assert.That(more.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(more.text, Is.EqualTo("+2"), "six components, four icons, two behind the count");
            }
            finally { window.Close(); }
        }

        // ---- Helpers ----------------------------------------------------------------------------------------------------

        private MixerHierarchyWindow OpenShowing()
        {
            var window = ScriptableObject.CreateInstance<MixerHierarchyWindow>();
            window.position = new Rect(-32000, -32000, 420, 600);
            var show = typeof(EditorWindow).GetMethod("ShowPopupWithMode", Flags);
            var showMode = typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode");
            show.Invoke(window, new object[] { System.Enum.Parse(showMode, "PopupMenu"), false });
            Repaint(window);
            window.RevealObject(a);
            Tick(window);
            var list = (Orbiters.Toolkit.Editor.VirtualList)typeof(MixerHierarchyWindow).GetField("list", Flags).GetValue(window);
            var model = (HierarchyModel)typeof(MixerHierarchyWindow).GetField("model", Flags).GetValue(window);
            list.SetFirst(list.First + list.TopOf(model.IndexOf(root.GetInstanceID())) / list.RowHeight);
            Repaint(window);
            return window;
        }

        private static void Tick(MixerHierarchyWindow window)
        {
            typeof(MixerHierarchyWindow).GetMethod("Tick", Flags).Invoke(window, null);
            typeof(MixerHierarchyWindow).GetMethod("RebuildNow", Flags).Invoke(window, null);
        }

        private static void Repaint(EditorWindow window) => typeof(EditorWindow).GetMethod("RepaintImmediately", Flags).Invoke(window, null);

        private static VisualElement Row(MixerHierarchyWindow window, string name) => window.rootVisualElement.Query(className: "mxh-row").ToList()
            .Where(r => r.resolvedStyle.display != DisplayStyle.None && r.layout.y >= 0)
            .FirstOrDefault(r => r.Q<Label>(className: "mxh-row__name")?.text == name);

        // The row a control is on.
        private static VisualElement Row(MixerHierarchyWindow window, VisualElement control)
        {
            for (var e = control; e != null; e = e.parent) if (e.ClassListContains("mxh-row")) return e;
            return null;
        }

        private static VisualElement Icon(MixerHierarchyWindow window, string row) =>
            Row(window, row)?.Query(className: "mxh-row__component").ToList().FirstOrDefault(i => i.resolvedStyle.display != DisplayStyle.None);

        private static void Send(MixerHierarchyWindow window, VisualElement element, EventBase evt)
        {
            evt.target = element;
            window.rootVisualElement.panel.visualTree.SendEvent(evt);
        }

        private static void Press(MixerHierarchyWindow window, VisualElement element, EventModifiers modifiers = EventModifiers.None)
        {
            var down = new Event { type = EventType.MouseDown, mousePosition = element.worldBound.center, button = 0, clickCount = 1, modifiers = modifiers };
            using (var evt = PointerDownEvent.GetPooled(down)) Send(window, element, evt);
        }

        private static void Move(MixerHierarchyWindow window, VisualElement element, Vector2 by)
        {
            var drag = new Event { type = EventType.MouseDrag, mousePosition = element.worldBound.center + by, button = 0, delta = by };
            using (var evt = PointerMoveEvent.GetPooled(drag))
            {
                // The button is held: a move without it is a release that happened outside the window.
                typeof(PointerMoveEvent).BaseType.GetProperty("pressedButtons").SetValue(evt, 1);
                Send(window, element, evt);
            }
        }

        private static void Release(MixerHierarchyWindow window, VisualElement element, EventModifiers modifiers = EventModifiers.None)
        {
            var up = new Event { type = EventType.MouseUp, mousePosition = element.worldBound.center, button = 0, clickCount = 1, modifiers = modifiers };
            using (var evt = PointerUpEvent.GetPooled(up)) Send(window, element, evt);
        }

        private static void Click(MixerHierarchyWindow window, VisualElement element, EventModifiers modifiers = EventModifiers.None)
        {
            Press(window, element, modifiers);
            Release(window, element, modifiers);
        }
    }
}
