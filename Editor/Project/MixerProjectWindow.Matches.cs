using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor
{
    // A filter on (kinds, or labels in the search): the folders holding nothing it keeps are dimmed, in the folder tree and
    // in the open folder's list; a folder holding kept files that are not on screen yet carries chips at the right of its
    // line, as the armature's bone buttons: one per file (up to three, named after it) that unfolds the way to it and
    // selects it, else one with the count that unfolds every folder on the way to them. The chips give way to the name:
    // fewer of them first, then the count alone, then none. Searching, the tree's chips lead to the results the list leaves
    // out (past its limit): they open that folder, leaving the search.
    internal sealed partial class MixerProjectWindow
    {
        private const int NamedJumps = 3;
        // A named chip's widest.
        private const float JumpWidest = 116f;
        private const string DimTooltip = "Nothing in this folder matches the filter";
        // A count chip unfolds at most this many folders, holding about this many kept files: the list's lines are read from
        // the disk folder by folder (7,700 scripts in 1,166 folders of the packages took 2 s).
        private const int JumpFolders = 250, JumpFiles = 1500;

        // What the filter keeps, by folder (null: no filter), and which of those files the right pane lists.
        [NonSerialized] private FolderMatches matches;
        [NonSerialized] private MatchesShown shown;
        // A chip never hidden (nor seen) that measures the chips' texts: a hidden chip measures nothing reliable.
        [NonSerialized] private Button jumpRuler;

        // What a line's chips stand for.
        private sealed class Jumps
        {
            public string Folder;
            public bool Tree, Open;
            public int Count;
            public readonly List<string> Files = new List<string>();
            public float Indent;
            // The line's width the chips were fitted to.
            public float Width = float.NaN;
        }

        /// <summary>Whether a filter is on: kinds, or labels (Unity's l: filter in the search).</summary>
        internal bool Filtering => kinds != ProjectKinds.None || LabelFiltered;
        private bool LabelFiltered => (" " + search).IndexOf(" l:", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>What the filter keeps, by folder (tests).</summary>
        internal FolderMatches Matches => matches;

        // Before the lists are made: outside a search, the project's files of the kinds kept (read once per filter and
        // project change). A search gives its own results (BuildSearchRows).
        private void UpdateMatches()
        {
            if (Searching) return;
            matches = kinds != ProjectKinds.None ? FolderMatches.OfKinds(kinds) : null;
        }

        // After the right pane is made: which kept files it lists.
        private void UpdateShown()
        {
            if (matches == null) { shown = null; return; }
            var listed = new List<string>(rows.Count);
            foreach (var row in rows) if (!row.IsHeading && !row.IsFolder && !row.IsSubAsset) listed.Add(row.Path);
            shown = new MatchesShown(matches, listed);
        }

        // ---- The chips on a folder's line ---------------------------------------------------------------------------------

        private VisualElement MakeJumps(VisualElement row)
        {
            if (jumpRuler == null || jumpRuler.panel == null)
            {
                jumpRuler = new Button { pickingMode = PickingMode.Ignore, focusable = false };
                // The chips' font, padding and margins (3 points between chips either way).
                jumpRuler.AddToClassList("mx-minichip");
                jumpRuler.AddToClassList("mxp-jump-ruler");
                jumpRuler.style.position = Position.Absolute;
                jumpRuler.style.visibility = Visibility.Hidden;
                root.Add(jumpRuler);
            }
            var jumps = MixerUi.Box("mxp-jumps", PickingMode.Ignore);
            for (int i = 0; i < NamedJumps; i++)
            {
                Button named = null;
                named = MixerUi.MiniChip(string.Empty, null, () => { if (jumps.userData is Jumps j && named.userData is string path) ShowMatch(path, j.Tree); }, "mxp-jump");
                jumps.Add(named);
            }
            jumps.Add(MixerUi.MiniChip(string.Empty, null, () => { if (jumps.userData is Jumps j) UnfoldMatches(j.Folder, j.Tree, j.Open); }, "mxp-jump mxp-jump--more"));
            jumps.Add(MixerUi.MiniChip(string.Empty, null, () => { if (jumps.userData is Jumps j) UnfoldMatches(j.Folder, j.Tree, j.Open); }, "mxp-jump mxp-jump--count"));
            // First laid out (no width before) or resized: as many chips as the new width holds.
            row.RegisterCallback<GeometryChangedEvent>(_ => RefitJumps(row));
            return jumps;
        }

        // Dims a folder's line the filter finds nothing in, and gives one holding files not on screen its chips.
        private void BindMatches(VisualElement row, ProjectItem item, bool inTree, float indent)
        {
            var jumps = row.Q(className: "mxp-jumps");
            // The right pane's folders while it lists them (not a search's or the recent assets' lines).
            bool folder = matches != null && item.IsFolder && item.Tag == null && !item.IsHeading && (inTree || (!Searching && !showRecent));
            bool dim = folder && !matches.Holds(item.Path);
            row.EnableInClassList(inTree ? "mxp-trow--dim" : "mxp-row--dim", dim);
            if (dim && string.IsNullOrEmpty(row.tooltip)) row.tooltip = DimTooltip;
            else if (!dim && row.tooltip == DimTooltip) row.tooltip = string.Empty;
            var state = jumps.userData as Jumps ?? new Jumps();
            jumps.userData = state;
            state.Files.Clear();
            state.Count = 0;
            // Chips only where they unfold something: not over a search's or the recent assets' list, nor the grid.
            if (folder && !dim && shown != null && shown.Matches == matches && (inTree || (!Searching && !GridMode)))
            {
                state.Folder = item.Path;
                state.Tree = inTree;
                state.Open = item.Expanded;
                state.Indent = indent;
                state.Count = shown.Hidden(item.Path, item.Expanded);
                if (state.Count > 0 && state.Count <= NamedJumps) state.Files.AddRange(shown.HiddenFiles(item.Path, item.Expanded, NamedJumps));
            }
            FitJumps(row);
        }

        // Fitted again when the line's width is no longer the one they were fitted to (a line bound before its list's
        // width settled: a scrollbar coming, the split moving).
        private void RefitJumps(VisualElement row)
        {
            if (row.Q(className: "mxp-jumps")?.userData is Jumps state && !(Mathf.Abs(state.Width - row.layout.width) <= 0.5f)) FitJumps(row);
        }

        // As many chips as fit beside the whole name: the named ones (fewer, with a "+2" for the rest), else the count with
        // what it counts, else the count alone, else none: the name is never cut for them.
        private void FitJumps(VisualElement row)
        {
            var jumps = row.Q(className: "mxp-jumps");
            if (!(jumps?.userData is Jumps state)) return;
            state.Width = row.layout.width;
            // Bound before the last layout: checked once that layout is done.
            row.schedule.Execute(() => RefitJumps(row));
            var chips = new List<Button>();
            foreach (var child in jumps.Children()) chips.Add((Button)child);
            Button more = chips[NamedJumps], count = chips[NamedJumps + 1];
            foreach (var chip in chips) MixerUi.Show(chip, false);
            MixerUi.Show(jumps, false);
            if (state.Count <= 0) return;
            var name = row.Q<Label>(className: state.Tree ? "mxp-trow__name" : "mxp-row__name");
            float free = FreeWidth(row, name, state.Indent);
            if (float.IsNaN(free)) return;
            float nameWidth = Measure(name, name.text);
            float room = free - nameWidth;
            float ChipWidth(Button chip, string text) => Mathf.Min(Measure(jumpRuler, text) + Horizontal(jumpRuler, true), JumpWidest) + Horizontal(jumpRuler, false);
            var shownChips = new List<(Button chip, string text)>();
            int files = state.Files.Count;
            if (files > 0 && files == state.Count)
            {
                for (int k = files; k >= 1 && shownChips.Count == 0; k--)
                {
                    float width = 0f;
                    for (int i = 0; i < k; i++) width += ChipWidth(chips[i], ChipName(state.Files[i]));
                    if (k < files) width += ChipWidth(more, "+" + (files - k));
                    if (width > room) continue;
                    for (int i = 0; i < k; i++) shownChips.Add((chips[i], ChipName(state.Files[i])));
                    if (k < files) shownChips.Add((more, "+" + (files - k)));
                }
            }
            if (shownChips.Count == 0)
            {
                string full = MatchesText(state.Count), plain = MixerUi.Count(state.Count);
                if (ChipWidth(count, full) <= room) shownChips.Add((count, full));
                else if (ChipWidth(count, plain) <= room) shownChips.Add((count, plain));
            }
            if (shownChips.Count == 0) return;
            MixerUi.Show(jumps, true);
            for (int i = 0; i < shownChips.Count; i++)
            {
                var (chip, text) = shownChips[i];
                chip.text = text;
                MixerUi.Show(chip, true);
                if (chip == more || chip == count) chip.tooltip = JumpsTooltip(state, chip == more ? state.Count - (shownChips.Count - 1) : state.Count, chip == more);
                else
                {
                    string path = state.Files[i];
                    chip.userData = path;
                    chip.tooltip = "Show " + System.IO.Path.GetFileName(path) + (state.Tree ? "\nin " + ParentOf(path) : "");
                }
            }
        }

        // The width a line has for its name and chips: the line less its padding and every other part shown on it.
        private static float FreeWidth(VisualElement row, Label name, float indent)
        {
            float width = row.layout.width;
            if (float.IsNaN(width) || width <= 0f) return float.NaN;
            float used = row.resolvedStyle.paddingLeft + row.resolvedStyle.paddingRight;
            bool known = true;
            void Add(VisualElement parent)
            {
                foreach (var child in parent.Children())
                {
                    if (child == name || child.ClassListContains("mxp-jumps") || child.style.display == DisplayStyle.None) continue;
                    if (child.Contains(name)) { Add(child); continue; }
                    if (child.ClassListContains("mx-spacer") || child.ClassListContains("mxp-row__line2")) continue;
                    float w = child is MixerIndent ? indent : child is Label text ? Measure(text, text.text) + Horizontal(text, true) : child.resolvedStyle.width;
                    if (float.IsNaN(w)) { known = false; continue; }
                    used += w + Horizontal(child, false);
                }
            }
            Add(row);
            // The chips' gap after the name, and a few points of slack for rounding.
            return known ? width - used - 10f : float.NaN;
        }

        // Texts measured, by font size and style (the same names and dates come back at every rebuild).
        private static readonly Dictionary<string, float> Measured = new Dictionary<string, float>(StringComparer.Ordinal);

        private static float Measure(TextElement element, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            var style = element.resolvedStyle;
            string key = style.fontSize + "|" + (int)style.unityFontStyleAndWeight + "|" + text;
            if (Measured.TryGetValue(key, out float width)) return width;
            width = Mathf.Ceil(element.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x) + 1f;
            if (Measured.Count >= 4096) Measured.Clear();
            Measured[key] = width;
            return width;
        }

        // Padding (inside) or margins (outside) left and right.
        private static float Horizontal(VisualElement element, bool inside)
        {
            var s = element.resolvedStyle;
            float a = inside ? s.paddingLeft + s.paddingRight : s.marginLeft + s.marginRight;
            return float.IsNaN(a) ? 0f : a;
        }

        private static string ChipName(string path) => System.IO.Path.GetFileNameWithoutExtension(path);

        // "12 scenes" with one kind kept, else the count.
        private string MatchesText(int count)
        {
            string noun = KindNoun(count);
            return MixerUi.Count(count) + (noun != null ? " " + noun : "");
        }

        private string KindNoun(int count)
        {
            if (LabelFiltered || kinds == ProjectKinds.None || (kinds & (kinds - 1)) != 0) return null;
            bool one = count == 1;
            switch (kinds)
            {
                case ProjectKinds.Scenes: return one ? "scene" : "scenes";
                case ProjectKinds.Prefabs: return one ? "prefab" : "prefabs";
                case ProjectKinds.Models: return one ? "model" : "models";
                case ProjectKinds.Materials: return one ? "material" : "materials";
                case ProjectKinds.Textures: return one ? "texture" : "textures";
                case ProjectKinds.Animations: return one ? "animation" : "animations";
                case ProjectKinds.Animators: return one ? "animator" : "animators";
                case ProjectKinds.Audio: return one ? "sound" : "sounds";
                case ProjectKinds.Scripts: return one ? "script" : "scripts";
                case ProjectKinds.Shaders: return one ? "shader" : "shaders";
                case ProjectKinds.Other: return one ? "asset" : "assets";
                default: return null;
            }
        }

        private string JumpsTooltip(Jumps state, int count, bool others)
        {
            string what = KindNoun(count) is string noun ? MixerUi.Count(count) + " " + (others ? "other " : "") + noun : MixerUi.Count(count) + (others ? " others" : count == 1 ? " match" : " matches");
            return state.Tree
                ? (state.Open ? "Show the " + what + " in this folder" : "Show this folder with its folders unfolded down to the " + what + " inside")
                : "Unfold the folders down to the " + what + " inside";
        }

        // ---- What the chips do --------------------------------------------------------------------------------------------

        /// <summary>
        /// A named chip: the file shown and selected, as a click on its line would. From the folder tree its folder opens on
        /// the right (the tree opened down to it); in the right pane the folders between unfold in place.
        /// </summary>
        internal void ShowMatch(string path, bool fromTree)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (fromTree || Searching || showRecent || !path.StartsWith(folder + "/", StringComparison.Ordinal))
                Navigate(ParentOf(path));
            Reveal(path);
            int index = IndexOf(path);
            if (index < 0) return;
            Pick(index, false, false);
            RevealIndex(index);
            RevealInTree(ParentOf(path));
        }

        /// <summary>
        /// A count chip: in the right pane, the folder and every folder on the way to the kept files it holds unfold; from the
        /// folder tree the folder also opens on the right that way, the tree opened down to them (an open folder of the tree
        /// whose own files were counted just opens on the right).
        /// </summary>
        internal void UnfoldMatches(string path, bool fromTree, bool open)
        {
            if (matches == null || string.IsNullOrEmpty(path)) return;
            var toFiles = matches.FoldersToOpen(path, true, JumpFolders, out bool cut, JumpFiles);
            if (fromTree)
            {
                if (!open)
                {
                    contentOpenSet.UnionWith(toFiles);
                    treeOpenSet.UnionWith(matches.FoldersToOpen(path, false, JumpFolders, out _));
                    treeDirty = true;
                }
                Navigate(path);
            }
            else
            {
                contentOpenSet.UnionWith(toFiles);
                RebuildNow();
                int index = IndexOf(path);
                if (index >= 0) RevealIndex(index);
            }
            if (cut && !open) toasts?.Show("Unfolded the first " + toFiles.Count.ToString("N0") + " folders.");
        }

        /// <summary>Scrolls a folder's line of the tree on screen (when the tree shows it).</summary>
        internal void RevealInTree(string path)
        {
            if (tree == null || path == null) return;
            int index = treeRows.FindIndex(r => r.Tag == null && r.Path == path);
            if (index >= 0) tree.Reveal(index);
        }
    }
}
