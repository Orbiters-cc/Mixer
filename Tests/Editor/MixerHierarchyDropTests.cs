using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// The Hierarchy's drops and their look, driven with drag events in a window far off screen: scene assets opened beside
    /// the scenes, objects dropped on an armature's bone buttons, the list scrolling while a drag rests at its edges, the
    /// indent narrowing for deep branches, and the armature row keeping its own icon. The fixture lives in a scene of its
    /// own (in a folder of its own, both removed afterwards), opened beside the user's scenes.
    /// </summary>
    public sealed class MixerHierarchyDropTests
    {
        // A folder of this run's own (never one that was there before), and the scenes this fixture opened: only those are
        // closed and only that folder deleted afterwards.
        private string folder;
        private readonly List<string> scenesOpened = new List<string>();
        private const System.Reflection.BindingFlags Members = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        private Scene scene, activeBefore;
        private GameObject root;
        private Object[] selectionBefore;
        private readonly List<Object> made = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            selectionBefore = Selection.objects;
            activeBefore = SceneManager.GetActiveScene();
            string folderName = "__MixerHierarchyDrop " + System.Guid.NewGuid().ToString("N");
            Assert.That(AssetDatabase.IsValidFolder("Assets/" + folderName), Is.False);
            Assert.That(AssetDatabase.CreateFolder("Assets", folderName), Is.Not.Empty, "the fixture's own folder is made");
            folder = "Assets/" + folderName;
            openSceneBefore = MixerHierarchyWindow.OpenSceneAdditive;
            pointerOverBefore = MixerHierarchyWindow.PointerOverWindow;
            // Off screen, the test windows are never under the system's pointer.
            MixerHierarchyWindow.PointerOverWindow = _ => true;
            // Every scene opened from now on and not open before is this fixture's (drops open scenes too).
            EditorSceneManager.sceneOpened += NoteOpened;
            // Scene files written as text: Unity makes no new scene beside an untitled one (the Test Runner's).
            foreach (string name in new[] { "Drop A", "Drop B", "Drop fixture" }) WriteScene(folder + "/" + name + ".unity", name == "Drop fixture" ? "MixerDropFixture" : name + " object");
            scene = EditorSceneManager.OpenScene(folder + "/Drop fixture.unity", OpenSceneMode.Additive);
            root = scene.GetRootGameObjects()[0];
            // New objects go to the active scene: the fixture's, never the user's.
            SceneManager.SetActiveScene(scene);
        }

        private System.Func<string, OpenSceneMode, Scene> openSceneBefore;
        private System.Func<MixerHierarchyWindow, bool> pointerOverBefore;

        private void NoteOpened(Scene opened, OpenSceneMode mode)
        {
            if (opened.path.StartsWith(folder + "/", System.StringComparison.Ordinal) && !scenesOpened.Contains(opened.path)) scenesOpened.Add(opened.path);
        }

        // A scene holding one empty object.
        private static void WriteScene(string path, string objectName)
        {
            System.IO.File.WriteAllText(path, string.Join("\n", new[]
            {
                "%YAML 1.1", "%TAG !u! tag:unity3d.com,2011:",
                "--- !u!1 &100", "GameObject:", "  m_ObjectHideFlags: 0", "  serializedVersion: 6", "  m_Component:", "  - component: {fileID: 101}",
                "  m_Layer: 0", "  m_Name: " + objectName, "  m_TagString: Untagged", "  m_IsActive: 1",
                "--- !u!4 &101", "Transform:", "  m_ObjectHideFlags: 0", "  m_GameObject: {fileID: 100}", "  serializedVersion: 2",
                "  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}", "  m_LocalPosition: {x: 0, y: 0, z: 0}", "  m_LocalScale: {x: 1, y: 1, z: 1}",
                "  m_Children: []", "  m_Father: {fileID: 0}", "",
            }));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }

        [TearDown]
        public void TearDown()
        {
            EditorSceneManager.sceneOpened -= NoteOpened;
            MixerHierarchyWindow.OpenSceneAdditive = openSceneBefore;
            MixerHierarchyWindow.PointerOverWindow = pointerOverBefore;
            DragAndDrop.PrepareStartDrag();
            Selection.objects = selectionBefore;
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
            if (activeBefore.IsValid() && activeBefore.isLoaded) SceneManager.SetActiveScene(activeBefore);
            // Only the scenes this fixture opened, by path.
            foreach (string path in scenesOpened)
            {
                var s = SceneManager.GetSceneByPath(path);
                if (s.IsValid() && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(s, true);
            }
            if (activeBefore.IsValid() && activeBefore.isLoaded && SceneManager.GetActiveScene() != activeBefore) SceneManager.SetActiveScene(activeBefore);
            // Only this run's own folder.
            if (folder != null && AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
        }

        // ---- The window, far off screen, and events sent to it ------------------------------------------------------

        private static MixerHierarchyWindow OpenHidden(float width = 420f, float height = 600f)
        {
            var window = ScriptableObject.CreateInstance<MixerHierarchyWindow>();
            window.position = new Rect(-32000, -32000, width, height);
            var show = typeof(EditorWindow).GetMethod("ShowPopupWithMode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var showMode = typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode");
            show.Invoke(window, new object[] { System.Enum.Parse(showMode, "PopupMenu"), false });
            Repaint(window);
            return window;
        }

        private static void Repaint(EditorWindow window) =>
            typeof(EditorWindow).GetMethod("RepaintImmediately", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(window, null);

        private static T Field<T>(MixerHierarchyWindow window, string name) => (T)typeof(MixerHierarchyWindow).GetField(name, Members).GetValue(window);
        private static Toolkit.Editor.VirtualList List(MixerHierarchyWindow window) => Field<Toolkit.Editor.VirtualList>(window, "list");
        private static HierarchyModel Model(MixerHierarchyWindow window) => Field<HierarchyModel>(window, "model");
        private static void Rebuild(MixerHierarchyWindow window) { typeof(MixerHierarchyWindow).GetMethod("RebuildNow", Members).Invoke(window, null); Repaint(window); }

        // Shown rows only (pooled rows off screen keep their last text).
        private static VisualElement RowNamed(MixerHierarchyWindow window, string name) => window.rootVisualElement.Query(className: "mxh-row").ToList()
            .Where(r => r.resolvedStyle.display != DisplayStyle.None && r.layout.y >= 0)
            .FirstOrDefault(r => r.Q<Label>(className: "mxh-row__name")?.text == name);

        // Puts a row at the top of the list (the user's own scenes come first and may fill it).
        private static void ScrollToTop(MixerHierarchyWindow window, int instanceId) => ScrollToIndex(window, Model(window).IndexOf(instanceId));

        private static void ScrollToIndex(MixerHierarchyWindow window, int index)
        {
            var list = List(window);
            list.SetFirst(list.First + list.TopOf(index) / list.RowHeight);
            Repaint(window);
        }

        private static void Send(MixerHierarchyWindow window, EventBase evt, VisualElement target)
        {
            evt.target = target;
            window.rootVisualElement.panel.visualTree.SendEvent(evt);
        }

        private static VisualElement At(MixerHierarchyWindow window, Vector2 point) => window.rootVisualElement.panel.Pick(point);

        private static void DragUpdated(MixerHierarchyWindow window, Vector2 point, VisualElement target = null)
        {
            using (var evt = DragUpdatedEvent.GetPooled(new Event { type = EventType.DragUpdated, mousePosition = point })) Send(window, evt, target ?? At(window, point));
        }

        private static void DragPerform(MixerHierarchyWindow window, Vector2 point, VisualElement target = null)
        {
            using (var evt = DragPerformEvent.GetPooled(new Event { type = EventType.DragPerform, mousePosition = point })) Send(window, evt, target ?? At(window, point));
        }

        private static void Dragging(params Object[] objects)
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = objects;
            DragAndDrop.paths = objects.Select(AssetDatabase.GetAssetPath).Where(p => !string.IsNullOrEmpty(p)).ToArray();
        }

        // ---- Scenes ---------------------------------------------------------------------------------------------------

        [Test]
        public void ScenesDroppedAboveASceneOpenBeforeItInTheirOrderAndOnlyOnce()
        {
            var a = AssetDatabase.LoadAssetAtPath<SceneAsset>(folder + "/Drop A.unity");
            var b = AssetDatabase.LoadAssetAtPath<SceneAsset>(folder + "/Drop B.unity");
            var window = OpenHidden();
            try
            {
                int scenesBefore = SceneManager.sceneCount;
                string undoBefore = Undo.GetCurrentGroupName();
                Rebuild(window);
                int headerIndex = Model(window).Rows.FindIndex(r => r.IsScene && r.Scene == scene);
                ScrollToIndex(window, headerIndex);
                var row = RowNamed(window, scene.name);
                Assert.That(row, Is.Not.Null, "the fixture scene's header shows");
                var point = new Vector2(row.worldBound.center.x, row.worldBound.yMin + 3f);
                Dragging(a, b);
                DragUpdated(window, point);
                var line = Field<VisualElement>(window, "dragLine");
                Assert.That(line.style.display.value, Is.EqualTo(DisplayStyle.Flex), "the drop line shows where the scenes go");
                Assert.That(line.style.top.value.value, Is.EqualTo(List(window).TopOf(headerIndex)).Within(0.5f), "above the header: before that scene");
                DragPerform(window, point);
                Assert.That(SceneManager.sceneCount, Is.EqualTo(scenesBefore + 2), "both scenes opened");
                var order = Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).path).ToList();
                int at = order.IndexOf(scene.path);
                Assert.That(order[at - 2], Does.EndWith("Drop A.unity"));
                Assert.That(order[at - 1], Does.EndWith("Drop B.unity"), "in the order dragged, just before the scene dropped on");
                var opened = SceneManager.GetSceneByPath(folder + "/Drop A.unity");
                Assert.That(opened.isLoaded, Is.True, "opened additively and loaded");
                Assert.That(opened.isDirty || scene.isDirty, Is.False, "nothing made dirty");
                Assert.That(Undo.GetCurrentGroupName(), Is.EqualTo(undoBefore), "nothing recorded for Undo (as Unity)");

                Dragging(a);
                DragUpdated(window, point);
                DragPerform(window, point);
                Assert.That(SceneManager.sceneCount, Is.EqualTo(scenesBefore + 2), "a scene already open is not opened twice");
            }
            finally
            {
                window.Close();
            }
        }

        [Test]
        public void ASceneDroppedOnAnObjectOpensAfterThatObjectsScene()
        {
            var a = AssetDatabase.LoadAssetAtPath<SceneAsset>(folder + "/Drop A.unity");
            var window = OpenHidden();
            try
            {
                Rebuild(window);
                var opened = window.DropScenes(new[] { a }, Model(window).Rows.First(r => !r.IsScene && r.Object == root), MixerHierarchyWindow.DropZone.Onto, unloaded: true);
                Assert.That(opened.Count, Is.EqualTo(1));
                Assert.That(opened[0].isLoaded, Is.False, "Alt opens it without loading it, as Unity");
                var order = Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).path).ToList();
                Assert.That(order.IndexOf(opened[0].path), Is.EqualTo(order.IndexOf(scene.path) + 1), "right after the scene of the object it was dropped on");
            }
            finally
            {
                window.Close();
            }
        }

        // ---- Armature -------------------------------------------------------------------------------------------------

        private Transform armature, head, leftHand;

        // A humanoid (an Animator with a human Avatar built from the bones): its armature row has the bone buttons.
        private GameObject MakeHumanoid()
        {
            var avatar = new GameObject("Drop humanoid");
            avatar.transform.SetParent(root.transform, false);
            armature = new GameObject("Armature").transform; armature.SetParent(avatar.transform, false);
            Transform Make(string name, Transform parent, Vector3 at) { var t = new GameObject(name).transform; t.SetParent(parent, false); t.localPosition = at; return t; }
            var hips = Make("Hips", armature, new Vector3(0f, 1f, 0f));
            var spine = Make("Spine", hips, new Vector3(0f, 0.1f, 0f));
            var chest = Make("Chest", spine, new Vector3(0f, 0.2f, 0f));
            var neck = Make("Neck", chest, new Vector3(0f, 0.2f, 0f));
            head = Make("Head", neck, new Vector3(0f, 0.1f, 0f));
            foreach (var side in new[] { "Left", "Right" })
            {
                float s = side == "Left" ? -1f : 1f;
                Make(side + "Foot", Make(side + "LowerLeg", Make(side + "UpperLeg", hips, new Vector3(0.1f * s, -0.05f, 0f)), new Vector3(0f, -0.45f, 0f)), new Vector3(0f, -0.45f, 0f));
                var hand = Make(side + "Hand", Make(side + "LowerArm", Make(side + "UpperArm", Make(side + "Shoulder", chest, new Vector3(0.05f * s, 0.15f, 0f)), new Vector3(0.1f * s, 0f, 0f)), new Vector3(0.25f * s, 0f, 0f)), new Vector3(0.25f * s, 0f, 0f));
                if (side == "Left") leftHand = hand;
            }
            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            var description = new HumanDescription
            {
                human = HumanTrait.BoneName.Where(n => transforms.Any(t => t.name == n.Replace(" ", ""))).Select(n => new HumanBone { humanName = n, boneName = n.Replace(" ", ""), limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                skeleton = transforms.Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray(),
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f, armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f,
            };
            var built = AvatarBuilder.BuildHumanAvatar(avatar, description);
            made.Add(built);
            Assert.That(built.isValid && built.isHuman, Is.True, "the fixture's human Avatar builds");
            avatar.AddComponent<Animator>().avatar = built;
            // Its body: a skinned mesh, so the avatar's own row has a picture.
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(avatar.transform, false);
            return avatar;
        }

        [Test]
        public void AnArmatureRowKeepsItsIconWhateverMeshesSitOnItsBones()
        {
            var avatar = MakeHumanoid();
            var hat = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hat.name = "Hat";
            hat.transform.SetParent(head, false);
            var model = new HierarchyModel();
            model.SetExpanded(root.GetInstanceID(), true);
            model.SetExpanded(avatar.GetInstanceID(), true);
            model.Rebuild(new HierarchyFilter());
            var armatureRow = model[model.IndexOf(armature.gameObject.GetInstanceID())];
            Assert.That(armatureRow.Bones, Is.Not.Null, "the root's child above the hips is the armature");
            Assert.That(armatureRow.HasMeshes, Is.True, "a mesh sits under one of its bones");
            var window = OpenHidden();
            try
            {
                window.RevealObject(armature.gameObject);
                ScrollToTop(window, avatar.GetInstanceID());
                var row = RowNamed(window, "Armature");
                Assert.That(row, Is.Not.Null);
                Assert.That(row.ClassListContains("mxh-row--picture"), Is.False, "no picture of the hat on the armature's row");
                Assert.That(row.Q(className: "mxh-row__thumbnail").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(row.Q(className: "mxh-row__glyph").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "the armature's own icon");
                Assert.That(row.Q<Label>(className: "mxh-row__detail").text, Is.Empty, "no count of the meshes on its bones either");
                var avatarRow = RowNamed(window, "Drop humanoid");
                Assert.That(avatarRow.ClassListContains("mxh-row--picture"), Is.True, "the avatar's own row still pictures the avatar");
            }
            finally
            {
                window.Close();
            }
        }

        private static Button BoneButton(MixerHierarchyWindow window, string label)
        {
            var row = RowNamed(window, "Armature");
            Assert.That(row, Is.Not.Null, "the armature's row shows");
            return row.Query<Button>(className: "mxh-bone").ToList().First(b => b.text == label);
        }

        [Test]
        public void AnObjectDroppedOnABoneButtonGoesUnderThatBoneKeepingWhereItIs()
        {
            var avatar = MakeHumanoid();
            var hat = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hat.name = "Hat";
            hat.transform.SetParent(root.transform, false);
            hat.transform.position = new Vector3(0.3f, 1.8f, 0.1f);
            var window = OpenHidden();
            try
            {
                window.RevealObject(armature.gameObject);
                ScrollToTop(window, avatar.GetInstanceID());
                var button = BoneButton(window, "Head");
                var point = button.worldBound.center;
                Dragging(hat);
                using (var enter = DragEnterEvent.GetPooled(new Event { type = EventType.DragUpdated, mousePosition = point })) Send(window, enter, button);
                Assert.That(button.ClassListContains("mxh-bone--drop"), Is.True, "the button lights as soon as the drag reaches it");
                DragUpdated(window, point, button);
                Assert.That(button.ClassListContains("mxh-bone--drop"), Is.True);
                Assert.That(DragAndDrop.visualMode, Is.EqualTo(DragAndDropVisualMode.Move));
                Undo.IncrementCurrentGroup();
                DragPerform(window, point, button);
                Assert.That(hat.transform.parent, Is.SameAs(head), "under the head bone");
                Assert.That(Vector3.Distance(hat.transform.position, new Vector3(0.3f, 1.8f, 0.1f)), Is.LessThan(1e-4f), "where it was in the world, as a drop on the bone's row");
                Assert.That(Selection.activeGameObject, Is.SameAs(hat), "the dropped object is selected");
                Assert.That(button.ClassListContains("mxh-bone--drop"), Is.False, "the light goes with the drop");
                Undo.PerformUndo();
                Assert.That(hat.transform.parent, Is.SameAs(root.transform), "one Undo puts it back");

                // The armature onto its own head: refused, as on the head's row.
                window.RevealObject(armature.gameObject);
                ScrollToTop(window, avatar.GetInstanceID());
                button = BoneButton(window, "Head");
                point = button.worldBound.center;
                Dragging(armature.gameObject);
                using (var enter = DragEnterEvent.GetPooled(new Event { type = EventType.DragUpdated, mousePosition = point })) Send(window, enter, button);
                Assert.That(button.ClassListContains("mxh-bone--drop"), Is.False, "nothing lights for an object dropped into itself");
                Assert.That(DragAndDrop.visualMode, Is.EqualTo(DragAndDropVisualMode.Rejected));
                DragPerform(window, point, button);
                Assert.That(armature.parent, Is.SameAs(avatar.transform), "the armature stays where it was");
            }
            finally
            {
                window.Close();
            }
        }

        [Test]
        public void APrefabDroppedOnABoneButtonIsMadeUnderThatBone()
        {
            var avatar = MakeHumanoid();
            var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            source.name = "Bracelet";
            var prefab = PrefabUtility.SaveAsPrefabAsset(source, folder + "/Bracelet.prefab");
            Object.DestroyImmediate(source);
            var window = OpenHidden();
            try
            {
                window.RevealObject(armature.gameObject);
                ScrollToTop(window, avatar.GetInstanceID());
                var button = BoneButton(window, "L hand");
                var point = button.worldBound.center;
                Dragging(prefab);
                DragUpdated(window, point, button);
                Assert.That(button.ClassListContains("mxh-bone--drop"), Is.True);
                Assert.That(DragAndDrop.visualMode, Is.EqualTo(DragAndDropVisualMode.Copy));
                Undo.IncrementCurrentGroup();
                DragPerform(window, point, button);
                var bracelet = leftHand.Find("Bracelet");
                Assert.That(bracelet, Is.Not.Null, "an instance under the left hand");
                Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(bracelet.gameObject), Is.SameAs(prefab), "a prefab instance, as a drop on a row makes");
                Assert.That(bracelet.localPosition.magnitude, Is.LessThan(1e-4f), "at the bone, as a drop on the bone's row");
                Assert.That(Selection.activeGameObject, Is.SameAs(bracelet.gameObject));
                Undo.PerformUndo();
                Assert.That(leftHand.Find("Bracelet"), Is.Null, "one Undo takes it away");
            }
            finally
            {
                window.Close();
            }
        }

        // ---- Edge scrolling -----------------------------------------------------------------------------------------------

        [Test]
        public void EdgeSpeedGrowsTowardTheEdgeAndIsZeroInTheMiddle()
        {
            Assert.That(MixerHierarchyWindow.EdgeSpeed(300f, 0f, 600f), Is.EqualTo(0f));
            Assert.That(MixerHierarchyWindow.EdgeSpeed(600f, 0f, 600f), Is.EqualTo(MixerHierarchyWindow.EdgeFastest).Within(0.01f), "at the edge: the fastest");
            Assert.That(MixerHierarchyWindow.EdgeSpeed(600f - MixerHierarchyWindow.EdgeBand + 0.5f, 0f, 600f), Is.EqualTo(MixerHierarchyWindow.EdgeSlowest).Within(0.5f));
            Assert.That(MixerHierarchyWindow.EdgeSpeed(-40f, 0f, 600f), Is.EqualTo(-MixerHierarchyWindow.EdgeFastest), "past the top edge: the fastest, upward");
            Assert.That(MixerHierarchyWindow.EdgeSpeed(10f, 0f, 600f), Is.LessThan(MixerHierarchyWindow.EdgeSpeed(20f, 0f, 600f)), "faster toward the edge");
        }

        [Test]
        public void ADragRestingAtAnEdgeScrollsOverTimeAndStopsAtTheEndOrWhenItLeaves()
        {
            for (int i = 0; i < 80; i++) new GameObject("Row " + i).transform.SetParent(root.transform, false);
            var moving = root.transform.GetChild(0).gameObject;
            var window = OpenHidden();
            try
            {
                Model(window).SetExpanded(root.GetInstanceID(), true);
                Rebuild(window);
                var list = List(window);
                list.SetFirst(0);
                Repaint(window);
                var viewport = list.Viewport.worldBound;
                var bottom = new Vector2(viewport.center.x, viewport.yMax - 2f);
                Dragging(moving);
                DragUpdated(window, bottom);
                Assert.That(window.EdgeScrolling, Is.True, "a drag in the bottom band starts the scrolling");
                double first = list.First;
                Assert.That(window.ScrollAtEdge(0.25f), Is.True);
                Assert.That(list.First - first, Is.GreaterThan(5d), "about a quarter second at the edge's speed (rows a second)");
                int under = list.ItemAt(list.WorldToLocal(bottom));
                Assert.That(Field<int>(window, "dropRow"), Is.EqualTo(under), "the drop follows the row now under the resting pointer");

                // The window's own timer, with no event coming while the pointer rests.
                first = list.First;
                System.Threading.Thread.Sleep(60);
                var panel = window.rootVisualElement.panel;
                var scheduler = panel.GetType().GetProperty("scheduler", Members).GetValue(panel, null);
                scheduler.GetType().GetMethod("UpdateScheduledEvents", Members).Invoke(scheduler, null);
                Assert.That(list.First, Is.GreaterThan(first), "the timer scrolls while the pointer rests");

                for (int i = 0; i < 1000 && window.ScrollAtEdge(0.1f); i++) { }
                Assert.That(list.First, Is.EqualTo(list.MaxFirst).Within(0.001d), "it stops at the end");

                var top = new Vector2(viewport.center.x, viewport.yMin + 2f);
                DragUpdated(window, top);
                first = list.First;
                Assert.That(window.ScrollAtEdge(0.1f), Is.True);
                Assert.That(list.First, Is.LessThan(first), "the top band scrolls up");

                // The pointer went into another window that told this one nothing: the next tick stops.
                MixerHierarchyWindow.PointerOverWindow = _ => false;
                System.Threading.Thread.Sleep(30);
                scheduler.GetType().GetMethod("UpdateScheduledEvents", Members).Invoke(scheduler, null);
                Assert.That(window.EdgeScrolling, Is.False, "the pointer left this window: no more scrolling");
                MixerHierarchyWindow.PointerOverWindow = _ => true;
                DragUpdated(window, top);
                Assert.That(window.EdgeScrolling, Is.True);

                using (var exited = DragExitedEvent.GetPooled(new Event { type = EventType.DragExited, mousePosition = top })) Send(window, exited, list.Viewport);
                Assert.That(window.EdgeScrolling, Is.False, "the drag ended or left: no more scrolling");
                DragUpdated(window, viewport.center);
                Assert.That(window.EdgeScrolling, Is.False, "nothing scrolls in the middle");

                // Past the list's edge inside this window (over the footer): the fastest.
                var footer = window.rootVisualElement.Q(className: "mxh-footer").worldBound.center;
                DragUpdated(window, footer, window.rootVisualElement);
                Assert.That(window.EdgeScrolling, Is.True, "over the footer, just past the list's edge, it scrolls");
                // Beside the window (no element of it under the pointer): nothing.
                DragUpdated(window, new Vector2(window.rootVisualElement.worldBound.xMax + 40f, bottom.y), window.rootVisualElement);
                Assert.That(window.EdgeScrolling, Is.False, "a pointer outside the window scrolls nothing");
                // Something the hierarchy does not take (a material): nothing.
                var material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, folder + "/Material.mat");
                Dragging(material);
                DragUpdated(window, bottom);
                Assert.That(window.EdgeScrolling, Is.False, "a material dragged at the edge scrolls nothing");
            }
            finally
            {
                window.Close();
            }
        }

        // ---- The place at release, failures, a bone under a resting pointer -----------------------------------------

        [Test]
        public void ADropGoesWhereThePointerIsAtReleaseEvenAfterTheRowsWereRebuilt()
        {
            var a = new GameObject("Row A"); a.transform.SetParent(root.transform, false);
            new GameObject("Row B").transform.SetParent(root.transform, false);
            var mover = new GameObject("Mover"); mover.transform.SetParent(root.transform, false);
            var window = OpenHidden();
            try
            {
                Model(window).SetExpanded(root.GetInstanceID(), true);
                Rebuild(window);
                ScrollToTop(window, root.GetInstanceID());
                var row = RowNamed(window, "Row A");
                var point = row.worldBound.center;
                Dragging(mover);
                DragUpdated(window, point);
                Assert.That(Field<int>(window, "dropRow"), Is.EqualTo(Model(window).IndexOf(a.GetInstanceID())), "the update kept Row A");
                // Something else changes the rows before the release: a new object comes first, Row A moves down.
                var inserted = new GameObject("Inserted"); inserted.transform.SetParent(root.transform, false); inserted.transform.SetSiblingIndex(0);
                typeof(MixerHierarchyWindow).GetMethod("ResetRows", Members).Invoke(window, null);
                Rebuild(window);
                ScrollToTop(window, root.GetInstanceID());
                var under = Model(window)[List(window).ItemAt(List(window).WorldToLocal(point))].Object;
                Assert.That(under, Is.SameAs(inserted), "the row under the pointer is now another object");
                Undo.IncrementCurrentGroup();
                DragPerform(window, point);
                Assert.That(mover.transform.parent, Is.SameAs(inserted.transform), "dropped on the row under the pointer at release, not the index kept");
            }
            finally
            {
                window.Close();
            }
        }

        [Test]
        public void ASceneThatFailsToOpenLeavesTheOthersPlacedAndTheDragEnded()
        {
            var a = AssetDatabase.LoadAssetAtPath<SceneAsset>(folder + "/Drop A.unity");
            var b = AssetDatabase.LoadAssetAtPath<SceneAsset>(folder + "/Drop B.unity");
            MixerHierarchyWindow.OpenSceneAdditive = (path, mode) =>
            {
                if (path.EndsWith("Drop A.unity", System.StringComparison.Ordinal)) throw new System.InvalidOperationException("broken on purpose");
                return EditorSceneManager.OpenScene(path, mode);
            };
            var window = OpenHidden();
            try
            {
                Rebuild(window);
                int headerIndex = Model(window).Rows.FindIndex(r => r.IsScene && r.Scene == scene);
                ScrollToIndex(window, headerIndex);
                var header = RowNamed(window, scene.name);
                var point = new Vector2(header.worldBound.center.x, header.worldBound.yMin + 3f);
                Dragging(a, b);
                DragUpdated(window, point);
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("broken on purpose"));
                DragPerform(window, point);
                Assert.That(SceneManager.GetSceneByPath(folder + "/Drop A.unity").IsValid(), Is.False, "the broken one did not open");
                var order = Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).path).ToList();
                Assert.That(order.IndexOf(folder + "/Drop B.unity"), Is.EqualTo(order.IndexOf(scene.path) - 1), "the other opened and went where it was dropped");
                Assert.That(window.rootVisualElement.Query<Label>().ToList().Any(l => l.text.Contains("Could not open Drop A")), Is.True, "the toast names the scene that failed");
                Assert.That(Field<VisualElement>(window, "dragLine").style.display.value, Is.EqualTo(DisplayStyle.None), "the drag's line is gone");
                Assert.That(Field<int>(window, "dropRow"), Is.EqualTo(-1), "and its state cleared");
            }
            finally
            {
                window.Close();
            }
        }

        [Test]
        public void ARestingPointerOverABoneButtonLightsItAfterTheListMovedUnderIt()
        {
            var avatar = MakeHumanoid();
            var hat = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hat.name = "Hat";
            hat.transform.SetParent(root.transform, false);
            var window = OpenHidden();
            try
            {
                window.RevealObject(armature.gameObject);
                ScrollToTop(window, avatar.GetInstanceID());
                var button = BoneButton(window, "Head");
                Dragging(hat);
                // What a scroll tick does once the rows moved: the same as a drag update at the resting pointer.
                window.HoverAt(button.worldBound.center);
                Assert.That(button.ClassListContains("mxh-bone--drop"), Is.True, "the button now under the pointer lights");
                Assert.That(Field<VisualElement>(window, "dragLine").style.display.value, Is.EqualTo(DisplayStyle.None), "no row line beside it");
                var plain = RowNamed(window, "Drop humanoid").worldBound.center;
                window.HoverAt(plain);
                Assert.That(button.ClassListContains("mxh-bone--drop"), Is.False, "it goes out once a row is under the pointer");
                Assert.That(Field<VisualElement>(window, "dragLine").style.display.value, Is.EqualTo(DisplayStyle.Flex), "and the row's line shows");
            }
            finally
            {
                window.Close();
            }
        }

        [Test]
        public void InsideAnArmatureOnlyTheAccessoryShowsAPicture()
        {
            var avatar = MakeHumanoid();
            var hat = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hat.name = "Hat";
            hat.transform.SetParent(head, false);
            // A helper the scan does not count as a bone (no skin, not humanoid), with an accessory on it.
            var helper = new GameObject("Hair helper");
            helper.transform.SetParent(head, false);
            var clip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clip.name = "Hair clip";
            clip.transform.SetParent(helper.transform, false);
            var window = OpenHidden(640f, 900f);
            try
            {
                window.RevealObject(clip);
                window.RevealObject(hat);
                ScrollToTop(window, armature.gameObject.GetInstanceID());
                var model = Model(window);
                Assert.That(model[model.IndexOf(helper.GetInstanceID())].IsBone, Is.False, "the helper is no bone to the scan");
                foreach (string plain in new[] { "Armature", "Head", "Hair helper" })
                {
                    var row = RowNamed(window, plain);
                    Assert.That(row, Is.Not.Null, plain + " shows");
                    Assert.That(row.ClassListContains("mxh-row--picture"), Is.False, plain + " takes no picture of what hangs on it");
                    Assert.That(row.ClassListContains("mxh-row--tall"), Is.False, plain + " stays one line");
                }
                foreach (string accessory in new[] { "Hat", "Hair clip" })
                    Assert.That(RowNamed(window, accessory).ClassListContains("mxh-row--picture"), Is.True, accessory + " pictures itself");
            }
            finally
            {
                window.Close();
            }
        }

        // ---- Indent ---------------------------------------------------------------------------------------------------------

        [Test]
        public void TheIndentStepNarrowsForDeepBranchesWithinItsFloor()
        {
            Assert.That(MixerHierarchyWindow.StepFor(400f, 0), Is.EqualTo(14f));
            Assert.That(MixerHierarchyWindow.StepFor(400f, 8), Is.EqualTo(14f), "eight levels fit in 40% of 400 points at 14");
            Assert.That(MixerHierarchyWindow.StepFor(400f, 20), Is.EqualTo(7f), "the name's room decides: (400 - 133 - 120) / 20, in half points");
            Assert.That(MixerHierarchyWindow.StepFor(600f, 24), Is.EqualTo(10f), "the 40% share decides: 240 / 24");
            Assert.That(MixerHierarchyWindow.StepFor(360f, 24), Is.EqualTo(4f), "a narrow window: (360 - 253) / 24 floored to 4");
            Assert.That(MixerHierarchyWindow.StepFor(400f, 15), Is.EqualTo(9.5f), "in half points");
            Assert.That(MixerHierarchyWindow.StepFor(400f, 60), Is.EqualTo(MixerHierarchyWindow.MinIndentStep), "never under the floor");
            Assert.That(MixerHierarchyWindow.MinIndentStep, Is.EqualTo(4f));
            for (int levels = 1; levels <= 30; levels++)
                for (float width = 240f; width <= 1600f; width += 40f)
                {
                    float step = MixerHierarchyWindow.StepFor(width, levels);
                    if (step > MixerHierarchyWindow.MinIndentStep)
                        Assert.That(width - levels * step - MixerHierarchyWindow.RowParts, Is.GreaterThanOrEqualTo(MixerHierarchyWindow.NameRoom - 0.01f), "the deepest name keeps its room (" + width + ", " + levels + ")");
                }
            Assert.That(MixerHierarchyWindow.StepFor(800f, 20), Is.EqualTo(14f), "a wider window fits them again");
            Assert.That(MixerHierarchyWindow.StepFor(float.NaN, 20), Is.EqualTo(14f), "before the first layout");
        }

        [Test]
        public void ADeepOpenBranchNarrowsTheRowsIndentAndAWiderWindowOrAFoldBringsItBack()
        {
            var t = root.transform;
            for (int i = 0; i < 24; i++) { var child = new GameObject("Level " + i).transform; child.SetParent(t, false); t = child; }
            var deepest = t.gameObject;
            var window = OpenHidden(560f);
            try
            {
                // A search shows the branch alone (open), whatever the user's scenes have open.
                var search = Field<TextField>(window, "searchField");
                search.value = "Level 23";
                Rebuild(window);
                var list = List(window);
                var model = Model(window);
                int levels = model.Rows.Max(r => r.Depth) - 1;
                Assert.That(levels, Is.GreaterThanOrEqualTo(24));
                float step = window.CurrentIndentStep;
                Assert.That(step, Is.LessThan(14f), "the deep branch narrows the step");
                Assert.That(step, Is.EqualTo(MixerHierarchyWindow.StepFor(list.layout.width, levels)));
                window.RevealObject(deepest);
                Repaint(window);
                var row = RowNamed(window, "Level 23");
                Assert.That(row, Is.Not.Null);
                var indent = row.Q(className: "mxh-row__indent");
                float expected = Mathf.Round((model[model.IndexOf(deepest.GetInstanceID())].Depth - 1) * step) + 4f;
                Assert.That(indent.layout.width, Is.EqualTo(expected).Within(0.5f), "the row is indented with that step");
                Assert.That(indent.layout.width, Is.LessThanOrEqualTo(list.layout.width * MixerHierarchyWindow.IndentShare + 4.5f), "within its share of the width");
                Assert.That(row.worldBound.xMax - row.Q<Label>(className: "mxh-row__name").worldBound.xMin, Is.GreaterThanOrEqualTo(MixerHierarchyWindow.NameRoom), "the deepest name keeps its room");

                // Wider: the step follows the window, with no rebuild.
                window.position = new Rect(-32000, -32000, 1400f, 600f);
                Repaint(window);
                Repaint(window);
                Assert.That(window.CurrentIndentStep, Is.EqualTo(MixerHierarchyWindow.StepFor(list.layout.width, levels)), "the step follows a resize");
                Assert.That(window.CurrentIndentStep, Is.GreaterThan(step));

                // Shallow rows only: back to 14.
                search.value = "MixerDropFixture";
                Rebuild(window);
                Assert.That(window.CurrentIndentStep, Is.EqualTo(14f), "back to the full step once the rows fit");
            }
            finally
            {
                window.Close();
            }
        }
    }
}
