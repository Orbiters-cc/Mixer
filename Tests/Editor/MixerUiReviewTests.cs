using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// The 2026-10-20 review of Mixer's UI: Revert asks before edits are lost (once, and only then), Edit Armature edits
    /// the rest pose from wherever it is entered, the Scene view's Commit and Revert never fall back to a mesh nobody
    /// opened, the selection moves the focus, and Join keeps Unity's order with the active object first.
    /// </summary>
    public sealed class MixerUiReviewTests
    {
        private const string Folder = "Assets/Orbiters/MixerUiReviewTests";
        private Scene scene;
        private GameObject root;
        private Transform lower, upper;
        private HashSet<EditTarget> targetsBefore;
        private MixerMode modeBefore;
        private EditTarget focusBefore;
        private bool restPoseBefore, symmetryBefore;
        private Object[] selectionBefore;
        private System.Func<string, string, string, bool> askBefore;

        [SetUp]
        public void SetUp()
        {
            targetsBefore = new HashSet<EditTarget>(MixerSession.Targets);
            modeBefore = MixerSceneTool.Mode;
            focusBefore = MixerSceneTool.FocusTarget;
            restPoseBefore = ArmatureEdit.Active;
            symmetryBefore = MixerSceneTool.Symmetry;
            selectionBefore = Selection.objects;
            askBefore = MixerConfirm.Ask;
            MixerSceneTool.Symmetry = false;
            scene = EditorSceneManager.NewPreviewScene();
            root = new GameObject("MixerUiReviewFixture");
            SceneManager.MoveGameObjectToScene(root, scene);
            lower = new GameObject("Leg_L").transform; lower.SetParent(root.transform, false);
            upper = new GameObject("Leg_R").transform; upper.SetParent(root.transform, false); upper.localPosition = new Vector3(0, 1f, 0);
            Toolkit.Editor.Meshes.MeshAssets.EnsureFolder(Folder);
        }

        [TearDown]
        public void TearDown()
        {
            MixerConfirm.Ask = askBefore;
            foreach (var t in MixerSession.Targets.ToList()) if (!targetsBefore.Contains(t)) MixerSession.Revert(t);
            MixerSceneTool.Mode = MixerMode.None;
            ArmatureEdit.Active = restPoseBefore;
            MixerSceneTool.FocusTarget = focusBefore;
            MixerSceneTool.Mode = modeBefore;
            MixerSceneTool.Symmetry = symmetryBefore;
            Selection.objects = selectionBefore;
            if (root != null) Object.DestroyImmediate(root);
            EditorSceneManager.ClosePreviewScene(scene);
            AssetDatabase.DeleteAsset(Folder);
        }

        private SkinnedMeshRenderer Skinned(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var skinned = go.AddComponent<SkinnedMeshRenderer>();
            var mesh = MixerCoreTestsFixtures.Cylinder(16, 8, 0.3f, 2f);
            AssetDatabase.CreateAsset(mesh, Folder + "/" + name + ".asset");
            skinned.sharedMesh = mesh;
            skinned.bones = new[] { lower, upper };
            skinned.rootBone = lower;
            return skinned;
        }

        private static void Inflate(EditTarget target) =>
            MixerSceneTool.StrokeBetween(target, Brushes.Named("Inflate"), new Vector3(0.3f, 1f, 0f), new Vector3(0.3f, 1.1f, 0f), 3, 0.3f, 1f, Vector3.forward);

        [Test]
        public void RevertAsksOnceAndOnlyWhenEditsWouldBeLost()
        {
            var body = MixerSession.Edit(Skinned("Body"));
            var shirt = MixerSession.Edit(Skinned("Shirt"));
            int asked = 0;
            bool answer = false;
            MixerConfirm.Ask = (title, message, ok) => { asked++; return answer; };

            Assert.That(MixerConfirm.Revert(new[] { body, shirt }), Is.EqualTo(2), "nothing to lose: both revert");
            Assert.That(asked, Is.EqualTo(0), "without asking");

            body = MixerSession.Edit(body.Renderer);
            shirt = MixerSession.Edit(shirt.Renderer);
            Inflate(body);
            Inflate(shirt);
            Assert.That(body.Document.Changed && shirt.Document.Changed, Is.True);
            Assert.That(MixerConfirm.Revert(new[] { body, shirt }), Is.EqualTo(0), "Cancel keeps the edits");
            Assert.That(asked, Is.EqualTo(1), "one question for both meshes");
            Assert.That(MixerSession.Targets, Has.Member(body).And.Member(shirt));
            answer = true;
            Assert.That(MixerConfirm.Revert(new[] { body, shirt }), Is.EqualTo(2));
            Assert.That(asked, Is.EqualTo(2));
            Assert.That(MixerSession.Targets, Has.No.Member(body).And.No.Member(shirt), "both originals are back");
        }

        [Test]
        public void EditArmatureEditsTheRestPoseWhereverItIsEntered()
        {
            var body = MixerSession.Edit(Skinned("Body"));
            ArmatureEdit.Active = false;
            MixerSceneTool.FocusTarget = body;
            MixerSceneTool.Mode = MixerMode.Armature;
            Assert.That(ArmatureEdit.Active, Is.True, "the mode strip, the MCP tool and the window all set the mode: rest-pose editing comes with it");
            MixerSceneTool.Mode = MixerMode.None;
            Assert.That(ArmatureEdit.Active, Is.False, "and leaves with it");
        }

        [Test]
        public void TheSceneViewCommandsNeverActOnAMeshNobodyOpened()
        {
            var body = MixerSession.Edit(Skinned("Body"));
            var shirt = MixerSession.Edit(Skinned("Shirt"));
            Selection.objects = new Object[0];
            MixerSceneTool.FocusTarget = body;
            Assert.That(MixerModes.CommandTarget(), Is.SameAs(body), "the focused mesh");
            MixerSession.Revert(body);
            Assert.That(MixerSceneTool.FocusTarget, Is.Null);
            Assert.That(MixerModes.CommandTarget(), Is.Null, "once it is gone, not the other mesh still open (a rig mate)");
            Selection.activeGameObject = shirt.Renderer.gameObject;
            Assert.That(MixerModes.CommandTarget(), Is.SameAs(shirt), "the selected edited mesh");
        }

        [Test]
        public void SelectingAnEditedMeshFocusesIt()
        {
            var body = MixerSession.Edit(Skinned("Body"));
            var shirt = MixerSession.Edit(Skinned("Shirt"));
            MixerSceneTool.FocusTarget = body;
            Selection.activeGameObject = shirt.Renderer.gameObject;
            MixerSceneTool.FollowSelection();
            Assert.That(MixerSceneTool.FocusTarget, Is.SameAs(shirt), "the selected mesh is the one the pages and Commit act on");
            Assert.That(MixerWindow.CurrentTarget(), Is.SameAs(shirt));
            Selection.activeGameObject = root;
            MixerSceneTool.FollowSelection();
            Assert.That(MixerSceneTool.FocusTarget, Is.SameAs(shirt), "selecting the avatar keeps the focused mesh");
            Selection.activeGameObject = upper.gameObject;
            MixerSceneTool.FollowSelection();
            Assert.That(MixerSceneTool.FocusTarget, Is.SameAs(shirt), "so does selecting one of its bones");
            Assert.That(MixerSceneTool.HoverTarget, Is.Null, "nothing is hovered outside the Scene view");
        }

        [Test]
        public void JoinKeepsUnitysOrderWithTheActiveObjectFirst()
        {
            var first = new GameObject("A"); first.transform.SetParent(root.transform, false);
            var deep = new GameObject("A child", typeof(MeshFilter), typeof(MeshRenderer)); deep.transform.SetParent(first.transform, false);
            var second = new GameObject("B", typeof(MeshFilter), typeof(MeshRenderer)); second.transform.SetParent(root.transform, false);
            var helper = new GameObject("__XRayGizmos_bones", typeof(MeshFilter), typeof(MeshRenderer)); helper.transform.SetParent(root.transform, false);
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
            try
            {
                foreach (var go in new[] { deep, second, helper }) go.GetComponent<MeshFilter>().sharedMesh = mesh;
                Assert.That(MixerWindow.CompareHierarchy(deep.transform, second.transform), Is.LessThan(0), "a child of the first root comes before the second root, whatever its sibling index");
                Selection.objects = new Object[] { second, first, helper };
                Selection.activeGameObject = second;
                var candidates = MixerWindow.JoinCandidates();
                Assert.That(candidates.Select(r => r.name), Is.EqualTo(new[] { "B", "A child" }), "the active object first (its space wins), the gizmos' helper left out");
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        private sealed class InspectorHost : EditorWindow { }

        [Test]
        public void TheShapeKeyPanelLinesUpItsColumnsAndItsSliderShowsTheEditedShape()
        {
            const string longName = "orbit face look in fix right with a name far too long for its column";
            var skinned = Skinned("Body");
            var deltas = new Vector3[skinned.sharedMesh.vertexCount];
            for (int v = 0; v < deltas.Length; v++) deltas[v] = new Vector3(0.01f, 0f, 0f);
            skinned.sharedMesh.AddBlendShapeFrame("A", 100f, deltas, null, null);
            skinned.sharedMesh.AddBlendShapeFrame(longName, 100f, deltas, null, null);
            var target = MixerSession.Edit(skinned);
            MixerSession.SetLayer(target, "Fresh", true);
            Inflate(target);

            var host = ScriptableObject.CreateInstance<InspectorHost>();
            var editor = UnityEditor.Editor.CreateEditor(skinned, typeof(SkinnedMeshRendererInspector));
            try
            {
                host.position = new Rect(-32000, -32000, 420, 900);
                var show = typeof(EditorWindow).GetMethod("ShowPopupWithMode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                show.Invoke(host, new object[] { System.Enum.Parse(typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode"), "PopupMenu"), false });
                host.rootVisualElement.Add(editor.CreateInspectorGUI());
                var refresh = typeof(SkinnedMeshRendererInspector).GetMethod("Refresh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                void Lay() { refresh.Invoke(editor, null); typeof(EditorWindow).GetMethod("RepaintImmediately", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(host, null); }
                Lay();
                VisualElement Row(string name) => host.rootVisualElement.Query(className: "mx-shape").ToList().First(r => r.name == name);
                Slider SliderOf(string name) => Row(name).Q<Slider>(className: "mx-shape__slider");

                var rows = host.rootVisualElement.Query(className: "mx-shape").ToList();
                Assert.That(rows.Select(r => r.name), Is.SupersetOf(new[] { "A", longName, "Fresh" }));
                foreach (var row in rows)
                {
                    var slider = row.Q<Slider>(className: "mx-shape__slider");
                    Assert.That(slider.worldBound.x, Is.EqualTo(SliderOf("A").worldBound.x).Within(0.01f), "every slider starts at the same place, whatever the name");
                    Assert.That(row.Q<TextField>(className: "mx-shape__value").worldBound.x, Is.EqualTo(Row("A").Q<TextField>(className: "mx-shape__value").worldBound.x).Within(0.01f), "and so does every value");
                    Assert.That(row.Q<Label>(className: "mx-shape__name").worldBound.xMax, Is.LessThanOrEqualTo(slider.worldBound.x), "a long name is cut short, not pushing the columns");
                    var track = slider.Q(className: "unity-base-slider__tracker").worldBound;
                    var knob = slider.Q(className: "unity-base-slider__dragger").worldBound;
                    Assert.That(knob.center.y, Is.EqualTo(track.center.y).Within(0.01f), "the knob sits on its track");
                }

                var fresh = SliderOf("Fresh");
                Assert.That(fresh.enabledSelf, Is.True, "the edited shape's slider can be moved");
                Assert.That(fresh.value, Is.EqualTo(100f), "shown whole while it is edited");
                fresh.value = 40f;
                Assert.That(target.Document.LayerWeight, Is.EqualTo(0.4f).Within(1e-4f), "the slider shows the new shape at its weight");
                Assert.That(Row("Fresh").Q<TextField>(className: "mx-shape__value").value, Is.EqualTo("40"));

                MixerSession.SetLayer(target, "Other", true);
                Lay();
                SliderOf("Fresh").value = 70f;
                Assert.That(target.Document.Layer, Is.EqualTo("Fresh"), "a shape only Mixer has becomes the edited one when its slider moves");
                Assert.That(target.Document.LayerWeight, Is.EqualTo(0.7f).Within(1e-4f));

                SliderOf("A").value = 25f;
                Assert.That(skinned.GetBlendShapeWeight(skinned.sharedMesh.GetBlendShapeIndex("A")), Is.EqualTo(25f), "the mesh's own shapes still set the renderer's weight");
            }
            finally
            {
                host.Close();
                Object.DestroyImmediate(editor);
            }
        }
        [Test]
        public void TypedWeightsTakeOneDecimalSeparatorAndRefuseTheRest()
        {
            float w;
            Assert.That(SkinnedMeshRendererInspector.TryWeight("12.5", out w) && w == 12.5f, Is.True);
            Assert.That(SkinnedMeshRendererInspector.TryWeight("12,5", out w) && w == 12.5f, Is.True, "a decimal comma");
            Assert.That(SkinnedMeshRendererInspector.TryWeight("1,000", out w) && w == 1f, Is.True, "one comma is the decimal separator, by rule");
            Assert.That(SkinnedMeshRendererInspector.TryWeight("1.000,5", out w), Is.False, "both separators: refused");
            Assert.That(SkinnedMeshRendererInspector.TryWeight("1,000,000", out w), Is.False, "several commas: refused");
            Assert.That(SkinnedMeshRendererInspector.TryWeight("1.000.000", out w), Is.False, "several points: refused");
            Assert.That(SkinnedMeshRendererInspector.TryWeight("100/4", out w) && w == 25f, Is.True, "a sum");
            Assert.That(SkinnedMeshRendererInspector.TryWeight("abc", out w), Is.False);
            Assert.That(SkinnedMeshRendererInspector.TryWeight("", out w), Is.False);
        }

        [Test]
        public void AWeightTypedOnAPrefabInstanceIsKeptAsAnOverride()
        {
            var source = new GameObject("Prefab body");
            SceneManager.MoveGameObjectToScene(source, scene);
            var mesh = Object.Instantiate(Resources.GetBuiltinResource<Mesh>("Cube.fbx"));
            mesh.AddBlendShapeFrame("Smile", 100f, new Vector3[mesh.vertexCount], null, null);
            AssetDatabase.CreateAsset(mesh, Folder + "/Prefab body.asset");
            var sourceRenderer = source.AddComponent<SkinnedMeshRenderer>();
            sourceRenderer.sharedMesh = mesh;
            // Its weights saved with it, as a model's or an avatar's prefab has them.
            sourceRenderer.SetBlendShapeWeight(0, 0f);
            var prefab = PrefabUtility.SaveAsPrefabAsset(source, Folder + "/Prefab body.prefab");
            Object.DestroyImmediate(source);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var renderer = instance.GetComponent<SkinnedMeshRenderer>();
            var host = ScriptableObject.CreateInstance<InspectorHost>();
            var editor = UnityEditor.Editor.CreateEditor(renderer, typeof(SkinnedMeshRendererInspector));
            try
            {
                host.position = new Rect(-32000, -32000, 420, 900);
                var show = typeof(EditorWindow).GetMethod("ShowPopupWithMode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                show.Invoke(host, new object[] { System.Enum.Parse(typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode"), "PopupMenu"), false });
                host.rootVisualElement.Add(editor.CreateInspectorGUI());
                typeof(SkinnedMeshRendererInspector).GetMethod("Refresh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(editor, null);
                typeof(EditorWindow).GetMethod("RepaintImmediately", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(host, null);
                var row = host.rootVisualElement.Query(className: "mx-shape").ToList().First(r => r.name == "Smile");
                row.Q<TextField>(className: "mx-shape__value").value = "37";
                Assert.That(renderer.GetBlendShapeWeight(0), Is.EqualTo(37f));
                // Unity turns what Undo recorded into prefab overrides when it flushes them, at the end of the editor's frame.
                Undo.FlushUndoRecordObjects();
                var modifications = PrefabUtility.GetPropertyModifications(instance) ?? new PropertyModification[0];
                Assert.That(modifications.Any(m => m.target is SkinnedMeshRenderer && m.propertyPath == "m_BlendShapeWeights.Array.data[0]" && m.value == "37"), Is.True,
                    "the typed weight is a prefab override, kept when the scene is saved and opened again: " + string.Join("; ", modifications.Where(m => !(m.target is Transform)).Select(m => (m.target != null ? m.target.GetType().Name : "null") + " " + m.propertyPath + "=" + m.value)));
                row.Q<Slider>(className: "mx-shape__slider").value = 55f;
                Undo.FlushUndoRecordObjects();
                modifications = PrefabUtility.GetPropertyModifications(instance) ?? new PropertyModification[0];
                Assert.That(modifications.Any(m => m.propertyPath == "m_BlendShapeWeights.Array.data[0]" && m.value == "55"), Is.True, "and so is the slider's");
            }
            finally
            {
                host.Close();
                Object.DestroyImmediate(editor);
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void AShapesWeightCanBeTypedAndFollowsTheSlider()
        {
            var skinned = Skinned("Body");
            var deltas = new Vector3[skinned.sharedMesh.vertexCount];
            for (int v = 0; v < deltas.Length; v++) deltas[v] = new Vector3(0.01f, 0f, 0f);
            skinned.sharedMesh.AddBlendShapeFrame("Smile", 100f, deltas, null, null);
            int smile = skinned.sharedMesh.GetBlendShapeIndex("Smile");
            var host = ScriptableObject.CreateInstance<InspectorHost>();
            var editor = UnityEditor.Editor.CreateEditor(skinned, typeof(SkinnedMeshRendererInspector));
            try
            {
                host.position = new Rect(-32000, -32000, 420, 900);
                var show = typeof(EditorWindow).GetMethod("ShowPopupWithMode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                show.Invoke(host, new object[] { System.Enum.Parse(typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode"), "PopupMenu"), false });
                host.rootVisualElement.Add(editor.CreateInspectorGUI());
                var refresh = typeof(SkinnedMeshRendererInspector).GetMethod("Refresh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                void Lay() { refresh.Invoke(editor, null); typeof(EditorWindow).GetMethod("RepaintImmediately", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(host, null); }
                Lay();
                var row = host.rootVisualElement.Query(className: "mx-shape").ToList().First(r => r.name == "Smile");
                var field = row.Q<TextField>(className: "mx-shape__value");
                var slider = row.Q<Slider>(className: "mx-shape__slider");
                Assert.That(field, Is.Not.Null, "the weight is a field");
                Assert.That(field.value, Is.EqualTo("0"));

                Undo.IncrementCurrentGroup();
                field.value = "37";
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(37f), "a typed weight goes to the renderer");
                Assert.That(slider.value, Is.EqualTo(37f), "and the slider follows it");
                Undo.PerformUndo();
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(0f), "one Undo, as the slider's");
                Lay();
                Assert.That(field.value, Is.EqualTo("0"), "the field shows the weight Undo put back");

                field.value = "150";
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(150f), "past 100, as Unity's own field takes");
                Assert.That(slider.highValue, Is.GreaterThanOrEqualTo(150f), "the slider widens to show it");
                field.value = "-20";
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(-20f));
                Assert.That(slider.lowValue, Is.LessThanOrEqualTo(-20f));
                // Typed for real: keys into the focused field, Enter applies.
                var panel = host.rootVisualElement.panel;
                TextField typing = field;
                // Keys go to the field's text, as the keyboard's do.
                void Key(char character, KeyCode code)
                {
                    using (var key = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, character = character, keyCode = code })) { key.target = typing.Q(className: "unity-text-element"); panel.visualTree.SendEvent(key); }
                }
                void Type(TextField into, string text)
                {
                    typing = into;
                    // A click into the field: the focus comes to it afresh.
                    if (panel.focusController.focusedElement != null) ((Focusable)panel.focusController.focusedElement).Blur();
                    Lay();
                    into.Focus();
                    // The window draws between two of the user's actions: the field's text is laid out before keys come.
                    Lay();
                    // Ctrl+A: what is typed replaces the whole weight.
                    using (var all = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, keyCode = KeyCode.A, modifiers = EventModifiers.Control })) { all.target = typing.Q(className: "unity-text-element"); panel.visualTree.SendEvent(all); }
                    foreach (char c in text) Key(c, KeyCode.None);
                }
                Type(field, "50+12,5");
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(-20f), "nothing applied while typing");
                Assert.That(field.text, Is.EqualTo("50+12,5"), "the keys typed the text");
                Key('\n', KeyCode.Return);
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(62.5f).Within(1e-4f), "Enter applies: a sum and a decimal comma, as Unity's number fields");
                Assert.That(field.value, Is.EqualTo("62.5"));
                // Typed, then the focus moves to another field: applied too.
                var other = new TextField();
                host.rootVisualElement.Add(other);
                Type(field, "44");
                Assert.That(field.text, Is.EqualTo("44"));
                other.Focus();
                Lay();
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(44f), "leaving the field applies it");
                // Both separators, or several of one: refused, nothing guessed.
                Type(field, "1.000,5");
                Key('\n', KeyCode.Return);
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(44f), "1.000,5 is refused");
                Assert.That(field.value, Is.EqualTo("44"));
                field.value = "1,000,000";
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(44f), "1,000,000 is refused");
                field.value = "62,5";
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(62.5f).Within(1e-4f));
                field.value = "abc";
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(62.5f).Within(1e-4f), "no number: nothing applied");
                Assert.That(field.value, Is.EqualTo("62.5"), "and the weight is shown again");

                // A press on the slider takes the focus from the field.
                field.Blur();
                Lay();
                slider.value = 80f;
                Assert.That(field.value, Is.EqualTo("80"), "the digits follow the slider live");
                skinned.SetBlendShapeWeight(smile, 12f);
                Lay();
                Assert.That(field.value, Is.EqualTo("12"), "and a weight set elsewhere (an animation, another inspector)");

                // Escape puts the shown weight back.
                field.Focus();
                field.SetValueWithoutNotify("99");
                using (var escape = KeyDownEvent.GetPooled('\0', KeyCode.Escape, EventModifiers.None)) { escape.target = (VisualElement)host.rootVisualElement.panel.focusController.focusedElement ?? field; host.rootVisualElement.panel.visualTree.SendEvent(escape); }
                Assert.That(field.value, Is.EqualTo("12"));
                Assert.That(skinned.GetBlendShapeWeight(smile), Is.EqualTo(12f), "Escape applies nothing");

                // As compact as the digits were, on the row's centre line.
                Assert.That(field.layout.width, Is.LessThanOrEqualTo(34.5f));
                Assert.That(field.worldBound.center.y, Is.EqualTo(row.worldBound.center.y).Within(0.51f), "the field sits on the row's centre");
                Assert.That(slider.Q(className: "unity-base-slider__tracker").worldBound.center.y, Is.EqualTo(row.worldBound.center.y).Within(0.51f), "and so does the slider's track (it hung 7 px low)");
                Assert.That(slider.Q(className: "unity-base-slider__dragger").worldBound.center.y, Is.EqualTo(row.worldBound.center.y).Within(0.51f), "and its knob");
            }
            finally
            {
                host.Close();
                Object.DestroyImmediate(editor);
            }
        }
    }
}
