using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// The Mixer Project answers the reflexes of Unity's Project window: a press selects only on release, so an asset
    /// dragged into an Inspector field leaves the Inspector on the object being edited, whichever list the drag starts from
    /// (the list, the icon grid, a search, the recent assets, the favourites); Copy, Cut and Paste are Unity's own. The
    /// fixture is a folder of Assets, the window a popup far off screen.
    /// </summary>
    public sealed class MixerProjectReflexTests
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private const string Root = "Assets/Orbiters/MixerProjectReflexTests";
        private const string Walk = Root + "/Walk.anim", Look = Root + "/Look.mat", Sub = Root + "/Sub";
        private static readonly string RecentFile = Path.Combine("Library", "Orbiters", "Mixer", "recent.json");
        private static readonly string FavouritesFile = Path.Combine("UserSettings", "Orbiters", "Mixer", "favourites.json");
        private Object[] selectionBefore;
        private Action<Object[]> dragBefore;
        private byte[] recentBefore, favouritesBefore;
        private readonly List<Object[]> dragged = new List<Object[]>();
        private GameObject edited;
        private MixerProjectWindow window;

        [SetUp]
        public void SetUp()
        {
            selectionBefore = Selection.objects;
            recentBefore = File.Exists(RecentFile) ? File.ReadAllBytes(RecentFile) : null;
            favouritesBefore = File.Exists(FavouritesFile) ? File.ReadAllBytes(FavouritesFile) : null;
            if (AssetDatabase.IsValidFolder(Root)) AssetDatabase.DeleteAsset(Root);
            Toolkit.Editor.Meshes.MeshAssets.EnsureFolder(Sub);
            AssetDatabase.CreateAsset(new AnimationClip(), Walk);
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")), Look);
            dragBefore = RowPress.StartUnityDrag;
            dragged.Clear();
            RowPress.StartUnityDrag = objects => dragged.Add(objects);
            // The object being edited: nothing of the user's scenes is touched, and it is saved in none of them.
            edited = new GameObject("MixerProjectEdited") { hideFlags = HideFlags.DontSave };
            window = Open();
            Selection.activeGameObject = edited;
        }

        [TearDown]
        public void TearDown()
        {
            if (window != null) window.Close();
            UnityAssetClipboard.Forget();
            RowPress.StartUnityDrag = dragBefore;
            Selection.objects = selectionBefore;
            if (edited != null) Object.DestroyImmediate(edited);
            if (AssetDatabase.IsValidFolder(Root)) AssetDatabase.DeleteAsset(Root);
            Restore(RecentFile, recentBefore, typeof(RecentAssets));
            Restore(FavouritesFile, favouritesBefore, typeof(ProjectFavourites));
        }

        private static void Restore(string file, byte[] before, Type owner)
        {
            if (before != null) File.WriteAllBytes(file, before);
            else if (File.Exists(file)) File.Delete(file);
            owner.GetField("entries", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, null);
        }

        // ---- Drags leave the selection, clicks select on release ------------------------------------------------------------

        [Test]
        public void DraggingFromTheListLeavesTheInspectorAlone() => DragLeavesTheSelection(() => Row("Look"), Asset(Look));

        [Test]
        public void DraggingFromTheGridLeavesTheInspectorAlone()
        {
            window.SetIconSize(64f);
            DragLeavesTheSelection(() => Tile("Look"), Asset(Look));
            Drag(Tile("Sub"));
            Assert.That(dragged.Single(), Is.EqualTo(new[] { Asset(Sub) }), "a folder too");
        }

        [Test]
        public void DraggingFromASearchLeavesTheInspectorAlone()
        {
            window.SetScope(SearchScope.Folder);
            window.SetSearch("Look");
            DragLeavesTheSelection(() => Row("Look"), Asset(Look));
        }

        [Test]
        public void DraggingFromTheRecentAssetsLeavesTheInspectorAlone()
        {
            RecentAssets.Note(Look);
            window.ShowRecent();
            DragLeavesTheSelection(() => Row("Look"), Asset(Look));
            // Beside the open folder in a wide window: a panel of its own.
            Call("FillRecentPanel");
            MixerUi.Show(window.rootVisualElement.Q(className: "mxp-recent"), true);
            DragLeavesTheSelection(() => Line("Look"), Asset(Look));
        }

        [Test]
        public void DraggingFromTheFavouritesLeavesTheInspectorAlone()
        {
            ProjectFavourites.AddAssets(new[] { Look });
            Call("MarkAllDirty");
            Call("RebuildNow");
            DragLeavesTheSelection(() => Shown("mxp-trow", "mxp-trow__name", "Look"), Asset(Look));
        }

        [Test]
        public void DraggingAPlaceAnAssetIsUsedLeavesTheInspectorAlone()
        {
            Call("FillUsages", Walk, new List<AssetUsages.Use> { new AssetUsages.Use { Target = Asset(Look), Title = "Look", Group = "Fixture" } });
            DragLeavesTheSelection(() => Line("Look"), Asset(Look));
        }

        // An unselected asset: pressed, dragged, dropped, then clicked.
        private void DragLeavesTheSelection(Func<VisualElement> element, Object asset)
        {
            dragged.Clear();
            Selection.activeGameObject = edited;
            Repaint();
            Press(element());
            Assert.That(Selection.objects, Is.EqualTo(new Object[] { edited }), "the press changes nothing");
            Move(element(), new Vector2(0f, 2f));
            Assert.That(dragged, Is.Empty, "a shaking hand is no drag");
            Move(element(), new Vector2(0f, 9f));
            Assert.That(dragged.Single(), Is.EqualTo(new[] { asset }), "the drag carries the pressed asset");
            Release(element());
            Assert.That(Selection.objects, Is.EqualTo(new Object[] { edited }), "nor do the drag and its end");
            dragged.Clear();
            Click(element());
            Assert.That(Selection.objects, Is.EqualTo(new[] { asset }), "a click selects");
            Assert.That(dragged, Is.Empty);
            Selection.activeGameObject = edited;
            Repaint();
        }

        [Test]
        public void DraggingOneOfSeveralSelectedAssetsDragsThemAllAndAClickSelectsItAlone()
        {
            Click(Row("Look"));
            Click(Row("Walk"), EventModifiers.Control);
            Assert.That(window.Picked, Is.EquivalentTo(new[] { Look, Walk }), "Ctrl+click adds");
            Drag(Row("Walk"));
            Assert.That(dragged.Single(), Is.EquivalentTo(new[] { Asset(Look), Asset(Walk) }));
            Assert.That(Selection.objects.Length, Is.EqualTo(2), "still both selected");
            Click(Row("Walk"));
            Assert.That(Selection.objects, Is.EqualTo(new[] { Asset(Walk) }), "a click without a drag selects it alone");
            Click(Row("Walk"), EventModifiers.Control);
            Assert.That(window.Picked, Is.Empty, "Ctrl+click removes");
        }

        [Test]
        public void ShiftClickSelectsTheRangeAndAReleaseElsewhereNothing()
        {
            Click(Row("Sub"));
            Press(Row("Walk"), EventModifiers.Shift);
            Assert.That(window.Picked, Is.EquivalentTo(new[] { Sub }), "Shift+press waits too");
            Release(Row("Walk"), EventModifiers.Shift);
            Assert.That(window.Picked, Is.EquivalentTo(new[] { Sub, Look, Walk }));
            Click(Row("Sub"));
            Press(Row("Look"));
            Release(Row("Walk"));
            Assert.That(window.Picked, Is.EquivalentTo(new[] { Sub }), "only a release over the pressed line is a click");
        }

        // ---- Copy, Cut and Paste ------------------------------------------------------------------------------------------

        [Test]
        public void CtrlCAndCtrlVCopyAssetsWithNothingFocusedInTheWindow()
        {
            Click(Row("Look"));
            Keystroke(KeyCode.C);
            Click(Row("Sub"));
            Keystroke(KeyCode.V);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(Sub + "/Look.mat"), Is.Not.Null, "into the highlighted folder");
            Assert.That(Asset(Look), Is.Not.Null, "the copied asset stays");
            Assert.That(Selection.objects, Is.EqualTo(new[] { Asset(Sub + "/Look.mat") }), "the copy is selected");
            window.Navigate(Root);
            Repaint();
            Click(Row("Walk"));
            Keystroke(KeyCode.V);
            Assert.That(Asset(Root + "/Look 1.mat"), Is.Not.Null, "beside the highlighted file, under a free name");
        }

        [Test]
        public void CtrlXAndCtrlVMoveAssets()
        {
            string guid = AssetDatabase.AssetPathToGUID(Look);
            Click(Row("Look"));
            Keystroke(KeyCode.X);
            Assert.That(Row("Look").ClassListContains("mxp-row--cut"), Is.True, "shown as cut");
            Keystroke(KeyCode.Escape);
            Assert.That(UnityAssetClipboard.HasCut || Row("Look").ClassListContains("mxp-row--cut"), Is.False, "Escape forgets the cut");
            Click(Row("Look"));
            Keystroke(KeyCode.X);
            Click(Row("Sub"));
            Keystroke(KeyCode.V);
            Assert.That(AssetDatabase.GUIDToAssetPath(guid), Is.EqualTo(Sub + "/Look.mat"), "the asset itself moved");
            Assert.That(window.Picked, Is.EquivalentTo(new[] { Sub + "/Look.mat" }));
            Assert.That(UnityAssetClipboard.Objects, Is.Empty, "a cut is pasted once");
        }

        [Test]
        public void ASubAssetIsCopiedOutAsAFileOfItsOwn()
        {
            AssetDatabase.AddObjectToAsset(new Material(Shader.Find("Standard")) { name = "Inner" }, Walk);
            AssetDatabase.SaveAssetIfDirty(Asset(Walk));
            Call("MarkAllDirty");
            Call("RebuildNow");
            Call("SetUnfolded", Walk, true, false);
            Repaint();
            Click(Row("Inner"));
            Keystroke(KeyCode.C);
            Click(Row("Sub"));
            Keystroke(KeyCode.V);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(Sub + "/Inner.mat"), Is.Not.Null);
        }

        [Test]
        public void TheClipboardIsTheOneOfUnitysProjectWindow()
        {
            Assert.That(UnityAssetClipboard.Available, Is.True, "AssetClipboardUtility, which Unity's Project window calls, exists in this Unity");
            var utility = typeof(EditorWindow).Assembly.GetType("UnityEditor.AssetClipboardUtility");
            var action = utility.GetNestedType("PerformedAction", BindingFlags.NonPublic);
            var all = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            // Copied in Unity's window, pasted here.
            Selection.activeObject = Asset(Walk);
            utility.GetMethod("CutCopySelectedAssets", all).Invoke(null, new[] { Enum.Parse(action, "Copy") });
            Click(Row("Sub"));
            Keystroke(KeyCode.V);
            Assert.That(Asset(Sub + "/Walk.anim"), Is.Not.Null);
            // Copied here, pasted in Unity's window (a one-column one: beside the selected file).
            window.Navigate(Root);
            Repaint();
            Click(Row("Look"));
            Keystroke(KeyCode.C);
            Selection.activeObject = Asset(Sub + "/Walk.anim");
            utility.GetMethod("PasteSelectedAssets", all).Invoke(null, new object[] { false });
            Assert.That(Asset(Sub + "/Look.mat"), Is.Not.Null);
        }

        [Test]
        public void F2CtrlDAndDeleteWorkWithNothingFocusedInTheWindow()
        {
            Click(Row("Look"));
            Keystroke(KeyCode.D);
            Assert.That(Asset(Root + "/Look 1.mat"), Is.Not.Null, "Ctrl+D duplicates");
            Assert.That(window.Picked, Is.EquivalentTo(new[] { Root + "/Look 1.mat" }), "once");
            Repaint();
            var ask = MixerProjectWindow.AskToDelete;
            MixerProjectWindow.AskToDelete = (_, __) => true;
            try { Keystroke(KeyCode.Delete, EventModifiers.None); }
            finally { MixerProjectWindow.AskToDelete = ask; }
            Assert.That(Asset(Root + "/Look 1.mat"), Is.Null, "Delete deletes");
            Click(Row("Look"));
            Keystroke(KeyCode.F2, EventModifiers.None);
            Assert.That(RenameField(), Is.Not.Null, "F2 renames");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ATextFieldKeepsItsOwnCopyCutAndPaste(bool rename)
        {
            string before = EditorGUIUtility.systemCopyBuffer;
            try
            {
                window.Focus();
                Click(Row("Look"));
                if (rename) { window.BeginRename(); Repaint(); }
                TextKeys.Check(window, rename ? RenameField() : window.rootVisualElement.Q<TextField>(className: "mxp-search"));
                Assert.That(UnityAssetClipboard.Objects, Is.Empty, "no asset was copied or cut");
                Assert.That(Directory.GetFiles(Root, "*.mat").Length, Is.EqualTo(1), "nor pasted");
            }
            finally { EditorGUIUtility.systemCopyBuffer = before; }
        }

        private TextField RenameField() => window.rootVisualElement.Query<TextField>(className: "mxp-row__rename").ToList()
            .SingleOrDefault(f => f.resolvedStyle.display != DisplayStyle.None && f.parent.resolvedStyle.display != DisplayStyle.None);

        // To a window with nothing focused inside: UIToolkit then gives keys to the panel's root, and commands to nothing.
        private void Keystroke(KeyCode key, EventModifiers modifiers = EventModifiers.Control)
        {
            window.rootVisualElement.panel.focusController.focusedElement?.Blur();
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = key, modifiers = modifiers });
            Repaint();
        }

        // ---- Helpers ----------------------------------------------------------------------------------------------------------

        private static Object Asset(string path) => AssetDatabase.LoadMainAssetAtPath(path);

        private static MixerProjectWindow Open()
        {
            var window = ScriptableObject.CreateInstance<MixerProjectWindow>();
            window.position = new Rect(-32000, -32000, 700, 600);
            var showMode = typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode");
            typeof(EditorWindow).GetMethod("ShowPopupWithMode", Flags).Invoke(window, new object[] { Enum.Parse(showMode, "PopupMenu"), false });
            Repaint(window);
            window.Navigate(Root);
            Repaint(window);
            return window;
        }

        private void Repaint() => Repaint(window);
        private static void Repaint(EditorWindow window) => typeof(EditorWindow).GetMethod("RepaintImmediately", Flags).Invoke(window, null);
        private void Call(string method, params object[] arguments) => typeof(MixerProjectWindow).GetMethod(method, Flags).Invoke(window, arguments);

        private VisualElement Shown(string cls, string nameCls, string name)
        {
            var found = window.rootVisualElement.Query(className: cls).ToList()
                .FirstOrDefault(r => r.resolvedStyle.display != DisplayStyle.None && r.layout.y >= 0 && r.Q<Label>(className: nameCls)?.text == name);
            Assert.That(found, Is.Not.Null, name + " is shown");
            return found;
        }

        private VisualElement Row(string name) => Shown("mxp-row", "mxp-row__name", name);
        private VisualElement Tile(string name) => Shown("mxp-tile", "mxp-tile__name", name);
        // A line of a side panel (the recent assets, the places an asset is used).
        private VisualElement Line(string name) => Shown("mxp-use", "mxp-use__title", name);

        private void Send(VisualElement element, EventBase evt)
        {
            evt.target = element;
            window.rootVisualElement.panel.visualTree.SendEvent(evt);
        }

        private static Event Mouse(EventType type, VisualElement element, Vector2 by, EventModifiers modifiers) =>
            new Event { type = type, mousePosition = element.worldBound.center + by, button = 0, clickCount = 1, modifiers = modifiers };

        private void Press(VisualElement element, EventModifiers modifiers = EventModifiers.None)
        {
            using (var evt = PointerDownEvent.GetPooled(Mouse(EventType.MouseDown, element, Vector2.zero, modifiers))) Send(element, evt);
        }

        private void Move(VisualElement element, Vector2 by)
        {
            using (var evt = PointerMoveEvent.GetPooled(Mouse(EventType.MouseDrag, element, by, EventModifiers.None)))
            {
                // The button is held: a move without it is a release that happened outside the window.
                typeof(PointerMoveEvent).BaseType.GetProperty("pressedButtons").SetValue(evt, 1);
                Send(element, evt);
            }
        }

        private void Release(VisualElement element, EventModifiers modifiers = EventModifiers.None)
        {
            using (var evt = PointerUpEvent.GetPooled(Mouse(EventType.MouseUp, element, Vector2.zero, modifiers))) Send(element, evt);
        }

        private void Click(VisualElement element, EventModifiers modifiers = EventModifiers.None)
        {
            Press(element, modifiers);
            Release(element, modifiers);
            Repaint();
        }

        private void Drag(VisualElement element)
        {
            dragged.Clear();
            Press(element);
            Move(element, new Vector2(0f, 12f));
            Release(element);
        }
    }
}
