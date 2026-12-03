using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// The Project window's filter on folders: the folders holding nothing it keeps are dimmed, the others carry chips to
    /// what they hold that is not on screen (named up to three, else counted), which unfold the way to it; with no filter
    /// nothing changes. The fixture is a folder of Assets named after a new GUID, removed afterwards; the Mixer Project
    /// windows' selections go to a list here, never to Unity's (the user's: other windows and tools follow it).
    /// </summary>
    public sealed class MixerProjectFilterTests
    {
        private string root;
        private readonly List<int[]> published = new List<int[]>();
        // The search field's switches, kept in the user's preferences.
        private static readonly string[] Prefs = { "Orbiters.Mixer.Search.Project.Regex", "Orbiters.Mixer.Search.Project.MatchCase" };
        private readonly Dictionary<string, bool?> prefsBefore = new Dictionary<string, bool?>();

        [SetUp]
        public void SetUp()
        {
            foreach (string key in Prefs) prefsBefore[key] = EditorPrefs.HasKey(key) ? EditorPrefs.GetBool(key) : (bool?)null;
            // Named after a new GUID (its first 12 digits: the name fits beside a chip in the tree).
            root = "Assets/MixerFilter-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            foreach (string folder in new[] { "Clips", "Clips/Deep", "Many", "Plain", "Empty" })
                Toolkit.Editor.Meshes.MeshAssets.EnsureFolder(root + "/" + folder);
            AssetDatabase.CreateAsset(new AnimationClip(), root + "/Clips/Walk.anim");
            AssetDatabase.CreateAsset(new AnimationClip(), root + "/Clips/Deep/Run.anim");
            AssetDatabase.CreateAsset(new AnimationClip(), root + "/Clips/Deep/Jump.anim");
            for (int i = 1; i <= 5; i++) AssetDatabase.CreateAsset(new AnimationClip(), root + "/Many/Clip " + i + ".anim");
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")), root + "/Plain/Look.mat");
        }

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.IsValidFolder(root)) AssetDatabase.DeleteAsset(root);
            published.Clear();
            foreach (var pair in prefsBefore) { if (pair.Value.HasValue) EditorPrefs.SetBool(pair.Key, pair.Value.Value); else EditorPrefs.DeleteKey(pair.Key); }
            MixerProjectWindow.NameLimit = 400;
        }

        // ---- Helpers ------------------------------------------------------------------------------------------------------

        private MixerProjectWindow OpenHidden(float width = 760f, float treeWidth = 230f)
        {
            var window = ScriptableObject.CreateInstance<MixerProjectWindow>();
            window.PublishSelection = ids => published.Add(ids);
            typeof(MixerProjectWindow).GetField("treeWidth", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(window, treeWidth);
            window.position = new Rect(-32000, -32000, width, 600);
            var show = typeof(EditorWindow).GetMethod("ShowPopupWithMode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var showMode = typeof(EditorWindow).Assembly.GetType("UnityEditor.ShowMode");
            show.Invoke(window, new object[] { Enum.Parse(showMode, "PopupMenu"), false });
            Repaint(window);
            return window;
        }

        // Twice: chips shown after the first layout (their line's width known) are laid out by the second.
        private static void Repaint(EditorWindow window)
        {
            var repaint = typeof(EditorWindow).GetMethod("RepaintImmediately", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            repaint.Invoke(window, null);
            repaint.Invoke(window, null);
        }

        private static bool Shown(VisualElement e)
        {
            for (var p = e; p != null; p = p.parent) if (p.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        private static VisualElement RowNamed(MixerProjectWindow window, string name) => window.rootVisualElement.Query(className: "mxp-row").ToList()
            .FirstOrDefault(r => Shown(r) && r.layout.y >= 0 && r.Q<Label>(className: "mxp-row__name")?.text == name);

        // The tree's line of a folder of the fixture, scrolled on screen (the project's own folders come before it).
        private VisualElement TreeRowNamed(MixerProjectWindow window, string name)
        {
            string path = name == System.IO.Path.GetFileName(root) ? root : new[] { "Clips", "Many", "Plain", "Empty" }.Contains(name) ? root + "/" + name : root + "/Clips/" + name;
            window.RevealInTree(path);
            Repaint(window);
            Repaint(window);
            return window.rootVisualElement.Query(className: "mxp-trow").ToList()
                .FirstOrDefault(r => Shown(r) && r.Q<Label>(className: "mxp-trow__name")?.text == name);
        }

        // The chips on the fixture's lines (the project's own folders may hold animations too).
        private List<string> FixtureChips(MixerProjectWindow window)
        {
            var names = new HashSet<string> { System.IO.Path.GetFileName(root), "Clips", "Deep", "Many", "Plain", "Empty" };
            return window.rootVisualElement.Query(className: "mxp-trow").ToList().Concat(window.rootVisualElement.Query(className: "mxp-row").ToList())
                .Where(r => Shown(r) && names.Contains(r.Q<Label>(className: r.ClassListContains("mxp-trow") ? "mxp-trow__name" : "mxp-row__name")?.text))
                .SelectMany(Chips).ToList();
        }

        private static List<string> Chips(VisualElement row) => row.Query<Button>(className: "mxp-jump").ToList().Where(Shown).Select(b => b.text).ToList();

        private static Button Chip(VisualElement row, string text) => row.Query<Button>(className: "mxp-jump").ToList().First(b => Shown(b) && b.text == text);

        private static void Press(MixerProjectWindow window, VisualElement element)
        {
            var down = new Event { type = EventType.MouseDown, mousePosition = element.worldBound.center, button = 0, clickCount = 1 };
            using (var evt = PointerDownEvent.GetPooled(down)) { evt.target = element; window.rootVisualElement.panel.visualTree.SendEvent(evt); }
            Assert.That(element.ClassListContains(MixerUi.PressedClass) || !Shown(element) || element.panel == null, Is.True, "the press shows at once");
            var up = new Event { type = EventType.MouseUp, mousePosition = element.worldBound.center, button = 0, clickCount = 1 };
            using (var evt = PointerUpEvent.GetPooled(up)) { evt.target = element; window.rootVisualElement.panel.visualTree.SendEvent(evt); }
            Repaint(window);
        }

        // The name keeps its whole width beside its chips (they give way first).
        private static void AssertChipsBesideNames(MixerProjectWindow window, string where)
        {
            foreach (var row in window.rootVisualElement.Query(className: "mxp-trow").ToList().Concat(window.rootVisualElement.Query(className: "mxp-row").ToList()))
            {
                var jumps = row.Q(className: "mxp-jumps");
                if (!Shown(row) || jumps == null || !Shown(jumps)) continue;
                var name = row.Q<Label>(className: row.ClassListContains("mxp-trow") ? "mxp-trow__name" : "mxp-row__name");
                float full = name.MeasureTextSize(name.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                var nameBox = name.worldBound;
                var chips = jumps.Query<Button>(className: "mxp-jump").ToList().Where(Shown).ToList();
                Assert.That(chips.All(c => c.worldBound.xMin >= nameBox.xMax - 0.5f), Is.True, where + ": the chips of " + name.text + " come after its name");
                Assert.That(chips.All(c => c.worldBound.xMax <= row.worldBound.xMax + 0.5f), Is.True, where + ": inside the line of " + name.text);
                Assert.That(nameBox.width, Is.GreaterThanOrEqualTo(full - 1.5f), where + ": the name " + name.text + " is not cut for its chips");
            }
        }

        // ---- The model ------------------------------------------------------------------------------------------------------

        [Test]
        public void FolderMatchesCountWhatEachFolderHoldsAndWhatALineLeavesOut()
        {
            var matches = new FolderMatches(new[] { "Assets/A/b2.anim", "Assets/A/b10.anim", "Assets/A/Deep/c.anim", "Assets/Z/d.anim", "Packages/p/e.anim", "Assets/A/b2.anim" });
            Assert.That(matches.Count, Is.EqualTo(5), "a file counts once");
            Assert.That(matches.Below("Assets"), Is.EqualTo(4));
            Assert.That(matches.Below("Assets/A"), Is.EqualTo(3));
            Assert.That(matches.Below("Packages"), Is.EqualTo(1));
            Assert.That(matches.Holds("Assets/Empty"), Is.False);
            Assert.That(matches.Own("Assets/A"), Is.EqualTo(new[] { "Assets/A/b2.anim", "Assets/A/b10.anim" }), "by name as Unity sorts (2 before 10)");
            Assert.That(matches.Folders("Assets"), Is.EqualTo(new[] { "Assets/A", "Assets/Z" }));
            Assert.That(matches.FoldersToOpen("Assets", true, 100, out bool cut), Is.EquivalentTo(new[] { "Assets", "Assets/A", "Assets/Z", "Assets/A/Deep" }), "a list showing files opens every folder holding one");
            Assert.That(cut, Is.False);
            Assert.That(matches.FoldersToOpen("Assets", false, 100, out _), Is.EquivalentTo(new[] { "Assets", "Assets/A" }), "the folder tree opens only the way to them");
            Assert.That(matches.FoldersToOpen("Assets/Empty", true, 100, out _), Is.Empty);
            Assert.That(matches.FoldersToOpen("Assets", true, 1, out cut), Has.Count.EqualTo(1));
            Assert.That(cut, Is.True, "past its limit (and four times as many folders looked at) it stops and says so");

            var none = new MatchesShown(matches, Array.Empty<string>());
            Assert.That(none.Dim("Assets/Empty"), Is.True);
            Assert.That(none.Hidden("Assets/A", false), Is.EqualTo(3), "folded: all it holds");
            Assert.That(none.Hidden("Assets/A", true), Is.EqualTo(2), "open: only its own files (its folders carry theirs)");
            Assert.That(none.HiddenFiles("Assets/A", false, 3), Is.EqualTo(new[] { "Assets/A/b2.anim", "Assets/A/b10.anim", "Assets/A/Deep/c.anim" }), "its own first, then folder by folder");

            var some = new MatchesShown(matches, new[] { "Assets/A/b2.anim", "Assets/A/Deep", "Assets/Other.anim" });
            Assert.That(some.Hidden("Assets/A", false), Is.EqualTo(2), "what is listed is not counted");
            Assert.That(some.Hidden("Assets", false), Is.EqualTo(3));
            Assert.That(some.HiddenFiles("Assets/A", false, 3), Is.EqualTo(new[] { "Assets/A/b10.anim", "Assets/A/Deep/c.anim" }));
        }

        [Test]
        public void TheProjectsFilesOfAKindAreReadOnceAndFollowImports()
        {
            var matches = FolderMatches.OfKinds(ProjectKinds.Animations);
            Assert.That(matches.Below(root), Is.EqualTo(8));
            Assert.That(matches.Holds(root + "/Plain"), Is.False);
            Assert.That(FolderMatches.OfKinds(ProjectKinds.Animations), Is.SameAs(matches), "kept until the project changes");
            Assert.That(FolderMatches.OfKinds(ProjectKinds.Materials).Below(root), Is.EqualTo(1));
            AssetDatabase.CreateAsset(new AnimationClip(), root + "/Plain/Wave.anim");
            Assert.That(FolderMatches.OfKinds(ProjectKinds.Animations).Below(root + "/Plain"), Is.EqualTo(1), "an import is followed at once");
            Assert.That(FolderMatches.OfKinds(ProjectKinds.Other).Holds(root + "/Empty"), Is.False, "folders are never kept files");
            FolderMatches.Forget();
            FolderMatches.OfKinds(ProjectKinds.Textures);
            Debug.Log("[MixerProjectFilterTests] reading the project's textures took " + FolderMatches.LastMilliseconds.ToString("F1") + " ms");
        }

        // ---- The window -----------------------------------------------------------------------------------------------------

        [Test]
        public void WithNoFilterNothingIsDimmedAndNoChipShows()
        {
            var window = OpenHidden();
            try
            {
                window.Navigate(root);
                Repaint(window);
                Assert.That(window.Matches, Is.Null);
                Assert.That(window.rootVisualElement.Query(className: "mxp-row--dim").ToList().Concat(window.rootVisualElement.Query(className: "mxp-trow--dim").ToList()), Is.Empty);
                Assert.That(window.rootVisualElement.Query<Button>(className: "mxp-jump").ToList().Where(Shown), Is.Empty);
                window.SetKinds(ProjectKinds.Animations);
                Repaint(window);
                Assert.That(RowNamed(window, "Plain").ClassListContains("mxp-row--dim"), Is.True);
                window.SetKinds(ProjectKinds.None);
                Repaint(window);
                Assert.That(RowNamed(window, "Plain").ClassListContains("mxp-row--dim"), Is.False, "Show everything puts it back");
                Assert.That(window.rootVisualElement.Query<Button>(className: "mxp-jump").ToList().Where(Shown), Is.Empty);
            }
            finally { window.Close(); }
        }

        [Test]
        public void AFilterDimsEmptyFoldersAndGivesTheOthersChips()
        {
            var window = OpenHidden();
            try
            {
                window.Navigate(root);
                window.SetKinds(ProjectKinds.Animations);
                Repaint(window);
                Assert.That(RowNamed(window, "Plain").ClassListContains("mxp-row--dim"), Is.True, "a folder holding no animation is dimmed");
                Assert.That(RowNamed(window, "Empty").ClassListContains("mxp-row--dim"), Is.True);
                Assert.That(RowNamed(window, "Clips").ClassListContains("mxp-row--dim"), Is.False);
                Assert.That(Chips(RowNamed(window, "Plain")), Is.Empty);
                Assert.That(Chips(RowNamed(window, "Clips")), Is.EqualTo(new[] { "Walk", "Jump", "Run" }), "three: one per file, its own first");
                Assert.That(Chips(RowNamed(window, "Many")), Is.EqualTo(new[] { "5 animations" }), "more: the count, in the filter's words");
                window.SetKinds(ProjectKinds.Animations | ProjectKinds.Materials);
                Repaint(window);
                Assert.That(Chips(RowNamed(window, "Many")), Is.EqualTo(new[] { "5" }), "several kinds: the count alone");
                Assert.That(RowNamed(window, "Plain").ClassListContains("mxp-row--dim"), Is.False);
                Assert.That(Chips(RowNamed(window, "Plain")), Is.EqualTo(new[] { "Look" }));
                AssertChipsBesideNames(window, "wide");
                window.SetKinds(ProjectKinds.None);
            }
            finally { window.Close(); }
        }

        [Test]
        public void ANamedChipUnfoldsTheWayAndSelectsTheFile()
        {
            var window = OpenHidden();
            try
            {
                window.Navigate(root);
                window.SetKinds(ProjectKinds.Animations);
                Repaint(window);
                Press(window, Chip(RowNamed(window, "Clips"), "Run"));
                string run = root + "/Clips/Deep/Run.anim";
                Assert.That(window.IndexOf(run), Is.GreaterThan(window.IndexOf(root + "/Clips/Deep")), "the folders between unfold in place");
                Assert.That(window.Folder, Is.EqualTo(root), "without opening another folder");
                Assert.That(window.Picked, Is.EquivalentTo(new[] { run }));
                Assert.That(published.Last(), Is.EqualTo(new[] { AssetDatabase.LoadMainAssetAtPath(run).GetInstanceID() }), "selected as a click on its line would");
                Assert.That(Chips(RowNamed(window, "Clips")), Is.Empty, "an open folder showing its files needs no chip");
                Assert.That(Chips(RowNamed(window, "Deep")), Is.Empty);

                Press(window, Chip(RowNamed(window, "Many"), "5 animations"));
                Assert.That(window.IndexOf(root + "/Many/Clip 5.anim"), Is.GreaterThan(window.IndexOf(root + "/Many")), "the count chip unfolds the way to all of them");
                Assert.That(Chips(RowNamed(window, "Many")), Is.Empty);
                window.SetKinds(ProjectKinds.None);
            }
            finally { window.Close(); }
        }

        [Test]
        public void TheFolderTreesChipsOpenTheTreeAndTheFolder()
        {
            var window = OpenHidden(900f, 360f);
            try
            {
                window.Navigate(root + "/Plain");
                window.SetKinds(ProjectKinds.Animations);
                Assert.That(TreeRowNamed(window, "Plain").ClassListContains("mxp-trow--dim"), Is.True, "the tree dims too");
                Assert.That(TreeRowNamed(window, "Empty").ClassListContains("mxp-trow--dim"), Is.True);
                var clips = TreeRowNamed(window, "Clips");
                Assert.That(Chips(clips), Is.EqualTo(new[] { "Walk", "Jump", "Run" }));
                Press(window, Chip(clips, "Jump"));
                string jump = root + "/Clips/Deep/Jump.anim";
                Assert.That(window.Folder, Is.EqualTo(root + "/Clips/Deep"), "its folder opens on the right");
                Assert.That(TreeRowNamed(window, "Deep"), Is.Not.Null, "the tree opens down to it");
                Assert.That(window.Picked, Is.EquivalentTo(new[] { jump }));
                Assert.That(published.Last(), Is.EqualTo(new[] { AssetDatabase.LoadMainAssetAtPath(jump).GetInstanceID() }));
                Assert.That(Chips(TreeRowNamed(window, "Deep")), Is.Empty, "what the right pane lists needs no chip");
                Assert.That(Chips(TreeRowNamed(window, "Clips")), Is.EqualTo(new[] { "Walk" }), "an open folder of the tree: its own files not listed");

                window.SetTreeOpen(root, false);
                Repaint(window);
                var top = TreeRowNamed(window, System.IO.Path.GetFileName(root));
                Assert.That(Chips(top), Is.EqualTo(new[] { "6 animations" }), "folded: all it holds less what is listed on the right");
                Press(window, Chip(top, "6 animations"));
                Assert.That(window.Folder, Is.EqualTo(root));
                foreach (string file in new[] { "Clips/Walk.anim", "Clips/Deep/Run.anim", "Clips/Deep/Jump.anim", "Many/Clip 1.anim", "Many/Clip 5.anim" })
                    Assert.That(window.IndexOf(root + "/" + file), Is.GreaterThanOrEqualTo(0), file + " is listed, the folders on its way unfolded");
                Assert.That(window.IndexOf(root + "/Plain/Look.mat"), Is.LessThan(0), "a dimmed folder stays folded");
                Assert.That(TreeRowNamed(window, "Deep"), Is.Not.Null);
                Assert.That(FixtureChips(window), Is.Empty, "everything is on screen now");
                window.SetKinds(ProjectKinds.None);
            }
            finally { window.Close(); }
        }

        [Test]
        public void ChipsGiveWayToTheNameInANarrowWindow()
        {
            string longFolder = root + "/A folder with a rather long name for the tree";
            Toolkit.Editor.Meshes.MeshAssets.EnsureFolder(longFolder + "/Inside");
            AssetDatabase.CreateAsset(new AnimationClip(), longFolder + "/Inside/Wave.anim");
            AssetDatabase.CreateAsset(new AnimationClip(), longFolder + "/Inside/Another clip with a long name.anim");
            var window = OpenHidden(360f, 150f);
            try
            {
                window.Navigate(root);
                window.SetKinds(ProjectKinds.Animations);
                Repaint(window);
                AssertChipsBesideNames(window, "360 points");
                var row = RowNamed(window, System.IO.Path.GetFileName(longFolder));
                Assert.That(Chips(row).Count, Is.LessThanOrEqualTo(1), "fewer chips, then the count alone");
                window.position = new Rect(-32000, -32000, 1100, 600);
                Repaint(window);
                Repaint(window);
                AssertChipsBesideNames(window, "1100 points");
                Assert.That(Chips(RowNamed(window, System.IO.Path.GetFileName(longFolder))), Is.EqualTo(new[] { "Another clip with a long name", "Wave" }), "wide: one per file");
                window.SetKinds(ProjectKinds.None);
            }
            finally { window.Close(); }
        }

        [Test]
        public void SearchingTheTreeDimsTheFoldersHoldingNoResult()
        {
            var window = OpenHidden();
            try
            {
                window.Navigate(root + "/Plain");
                window.SetKinds(ProjectKinds.Animations);
                window.SetSearch("Run");
                Assert.That(window.IndexOf(root + "/Clips/Deep/Run.anim"), Is.GreaterThanOrEqualTo(0));
                Assert.That(TreeRowNamed(window, "Clips").ClassListContains("mxp-trow--dim"), Is.False, "it holds a result");
                Assert.That(TreeRowNamed(window, "Many").ClassListContains("mxp-trow--dim"), Is.True, "it holds none");
                Assert.That(FixtureChips(window), Is.Empty, "the results are all listed: no chips");
                window.SetKinds(ProjectKinds.None);
                Repaint(window);
                Assert.That(TreeRowNamed(window, "Many").ClassListContains("mxp-trow--dim"), Is.False, "a search with no filter dims nothing");
                window.SetSearch(string.Empty);
            }
            finally { window.Close(); }
        }

        // ---- Review fixes -------------------------------------------------------------------------------------------------

        // "l:label Walk": what assets hold inside counts only for the assets the label keeps, in the list and for the tree.
        [Test]
        public void ALabelHoldsForWhatAssetsHoldInsideToo()
        {
            string label = "MixerFilter" + System.IO.Path.GetFileName(root).Substring(12);
            AssetDatabase.SetLabels(AssetDatabase.LoadMainAssetAtPath(root + "/Clips/Walk.anim"), new[] { label });
            var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(root + "/Many/Moves.controller");
            controller.AddParameter("WalkSpeedOfMixerFilter", AnimatorControllerParameterType.Float);
            AssetDatabase.SaveAssets();
            Assert.That(AssetContentIndex.RefreshNow(), Is.True, "the content index was read in time");
            var window = OpenHidden();
            try
            {
                window.Navigate(root + "/Plain");
                window.SetSearch("l:" + label + " WalkSpeedOfMixerFilter");
                Assert.That(window.IndexOf(root + "/Many/Moves.controller"), Is.LessThan(0), "the controller holds the word but has not the label");
                Assert.That(window.Matches.Holds(root + "/Many"), Is.False);
                Assert.That(TreeRowNamed(window, "Many").ClassListContains("mxp-trow--dim"), Is.True);
                window.SetSearch("l:" + label + " Walk");
                Assert.That(window.IndexOf(root + "/Clips/Walk.anim"), Is.GreaterThanOrEqualTo(0));
                Assert.That(window.Matches.Holds(root + "/Clips"), Is.True);
                Assert.That(window.Matches.Holds(root + "/Many"), Is.False);

                // More than the list holds: the omitted one's folder is not dimmed and its chip leads to it.
                AssetDatabase.SetLabels(AssetDatabase.LoadMainAssetAtPath(root + "/Many/Clip 3.anim"), new[] { label });
                MixerProjectWindow.NameLimit = 1;
                window.SetSearch("l:" + label);
                Assert.That(window.Rows.Count(r => !r.IsHeading), Is.EqualTo(1), "one name listed");
                string omitted = window.IndexOf(root + "/Clips/Walk.anim") >= 0 ? root + "/Many/Clip 3.anim" : root + "/Clips/Walk.anim";
                string holder = omitted.Contains("/Many/") ? "Many" : "Clips";
                Assert.That(window.Matches.Contains(omitted), Is.True, "every hit counts, past the list's limit");
                var row = TreeRowNamed(window, holder);
                Assert.That(row.ClassListContains("mxp-trow--dim"), Is.False);
                Assert.That(Chips(row), Is.EqualTo(new[] { System.IO.Path.GetFileNameWithoutExtension(omitted) }), "a chip to the result the list leaves out");
                Press(window, Chip(row, System.IO.Path.GetFileNameWithoutExtension(omitted)));
                Assert.That(window.Picked, Is.EquivalentTo(new[] { omitted }), "shown in its folder");
                window.SetSearch(string.Empty);
            }
            finally { window.Close(); }
        }

        // A folder named like a file is never a match, and moving it leaves nothing at its old paths.
        [Test]
        public void AFolderNamedLikeAFileIsNoMatch()
        {
            string odd = root + "/Plain/Walk.anim";
            Toolkit.Editor.Meshes.MeshAssets.EnsureFolder(odd);
            AssetDatabase.CreateAsset(new AnimationClip(), odd + "/Step.anim");
            var matches = FolderMatches.OfKinds(ProjectKinds.Animations);
            Assert.That(matches.Contains(odd), Is.False, "a folder, whatever its name");
            Assert.That(matches.Contains(odd + "/Step.anim"), Is.True);
            FolderMatches.Forget();
            matches = FolderMatches.OfKinds(ProjectKinds.Animations);
            Assert.That(matches.Contains(odd), Is.False, "read again from the whole project too");
            Assert.That(AssetDatabase.MoveAsset(odd, root + "/Empty/Walk.anim"), Is.Empty);
            matches = FolderMatches.OfKinds(ProjectKinds.Animations);
            Assert.That(matches.Contains(odd + "/Step.anim"), Is.False, "nothing left at the old paths");
            Assert.That(matches.Holds(root + "/Plain"), Is.False);
            Assert.That(matches.Contains(root + "/Empty/Walk.anim/Step.anim"), Is.True);
            Assert.That(matches.Contains(root + "/Empty/Walk.anim"), Is.False);
            var window = OpenHidden();
            try
            {
                window.SetKinds(ProjectKinds.Animations);
                window.SetSearch("Walk");
                Assert.That(window.Matches.Contains(root + "/Empty/Walk.anim"), Is.False, "nor in a search");
                Assert.That(window.Matches.Contains(root + "/Clips/Walk.anim"), Is.True);
                window.SetSearch(string.Empty);
                window.SetKinds(ProjectKinds.None);
            }
            finally { window.Close(); }
        }

        // A regular expression that does not read: the tree no longer dims by the previous query.
        [Test]
        public void AnInvalidRegularExpressionClearsTheTreesDimming()
        {
            var window = OpenHidden();
            try
            {
                window.Navigate(root + "/Plain");
                window.SetKinds(ProjectKinds.Animations);
                window.SetSearch("Run");
                Assert.That(TreeRowNamed(window, "Many").ClassListContains("mxp-trow--dim"), Is.True);
                window.SetSearch("Run(", regex: true, matchCase: false);
                Assert.That(window.Matches, Is.Null, "no query, nothing kept by it");
                Assert.That(TreeRowNamed(window, "Many").ClassListContains("mxp-trow--dim"), Is.False, "the tree is bound again");
                window.SetSearch(string.Empty, regex: false, matchCase: false);
                window.SetKinds(ProjectKinds.None);
            }
            finally { window.Close(); }
        }
    }
}
