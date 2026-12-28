using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using Orbiters.Toolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor
{
    // The two lists: the folder tree on the left; on the right the open folder (folders unfolding in place), the recent
    // assets or a search; the path bar above it.
    internal sealed partial class MixerProjectWindow
    {
        internal const string RecentPath = "\u0001recent";
        internal const string PackagesPath = "Packages";
        private const int UnfoldLimit = 1500;
        private const int InsideLimit = 300;
        /// <summary>The names a search lists at most (tests lower it).</summary>
        internal static int NameLimit = 400;

        private readonly List<ProjectItem> treeRows = new List<ProjectItem>();
        private readonly List<ProjectItem> rows = new List<ProjectItem>();
        // Where each path is in the rows (found once per rebuild: a selection of thousands looks each one up).
        private readonly Dictionary<string, int> rowIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> packageNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, Texture> previewCache = new Dictionary<string, Texture>(StringComparer.Ordinal);
        private VisualElement crumbs;
        private Button unfoldButton, foldButton;
        private bool previewsWaiting;
        private double lastPreviewPoll;

        /// <summary>The lines on the right (tests).</summary>
        internal IReadOnlyList<ProjectItem> Rows => rows;

        private ProjectItem Row(int index) => index >= 0 && index < rows.Count ? rows[index] : null;
        private ProjectItem TreeRow(int index) => index >= 0 && index < treeRows.Count ? treeRows[index] : null;

        /// <summary>The line showing <paramref name="path"/> on the right, or -1.</summary>
        internal int IndexOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return -1;
            return rowIndex.TryGetValue(path, out int index) ? index : -1;
        }

        private static ProjectItem Heading(string text) => new ProjectItem { IsHeading = true, Name = text, Path = string.Empty };

        // ---- The folder tree ----------------------------------------------------------------------------------------

        private void RebuildTree()
        {
            treeDirty = false;
            treeRows.Clear();
            // Docked at the right, the recent assets need no line here.
            if (!recentDocked) treeRows.Add(new ProjectItem { Path = RecentPath, Name = "Recent" });
            AddFavouriteRows();
            AddTreeFolder("Assets", "Assets", 0);
            var packages = ProjectFiles.Packages();
            packageNames.Clear();
            foreach (var (path, name) in packages) packageNames[path] = name;
            bool open = treeOpenSet.Contains(PackagesPath);
            treeRows.Add(new ProjectItem { Path = PackagesPath, Name = "Packages", IsFolder = true, HasChildren = packages.Count > 0, Expanded = open && packages.Count > 0 });
            if (open) foreach (var (path, name) in packages) AddTreeFolder(path, name, 1);
            tree.SetItemCount(treeRows.Count, keepAtEnd: false);
            tree.RefreshRows();
        }

        private void AddTreeFolder(string path, string name, int depth)
        {
            var children = treeOpenSet.Contains(path) ? ProjectFiles.Folders(path) : null;
            bool hasChildren = children != null ? children.Count > 0 : ProjectFiles.HasChildren(path, foldersOnly: true);
            treeRows.Add(new ProjectItem { Path = path, Name = name, IsFolder = true, Depth = depth, HasChildren = hasChildren, Expanded = children != null && hasChildren, Empty = !hasChildren && !ProjectFiles.HasChildren(path, false) });
            if (children == null) return;
            foreach (string child in children) AddTreeFolder(child, System.IO.Path.GetFileName(child), depth + 1);
        }

        private void ToggleTree(string path, bool open, bool recursive)
        {
            if (open) treeOpenSet.Add(path); else treeOpenSet.Remove(path);
            if (recursive)
            {
                var below = path == PackagesPath ? packageNames.Keys.ToList() : ProjectFiles.FoldersBelow(path, UnfoldLimit);
                foreach (string sub in below) { if (open) treeOpenSet.Add(sub); else treeOpenSet.Remove(sub); }
            }
            treeDirty = true;
            RebuildNow();
        }

        /// <summary>Folds or unfolds a folder of the tree, as its arrow does (tests).</summary>
        internal void SetTreeOpen(string path, bool open) => ToggleTree(path, open, false);

        private VisualElement MakeTreeRow()
        {
            var row = MixerUi.Box("mxp-trow");
            row.Add(new MixerIndent("mxp-trow__indent"));
            row.Add(MixerUi.Icon(IconGlyph.Chevron, "", null, evt =>
            {
                var item = TreeRow(tree.ItemOf(row));
                if (item != null && item.Path == FavouritesPath) { favouritesFolded = !favouritesFolded; treeDirty = true; RebuildNow(); }
                else if (item != null && item.HasChildren) ToggleTree(item.Path, !item.Expanded, evt.altKey);
                evt.StopPropagation();
            }, "mxp-trow__chevron"));
            var icon = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            icon.AddToClassList("mxp-trow__icon");
            row.Add(icon);
            var glyph = new VectorIcon(IconGlyph.Clock);
            glyph.AddToClassList("mxp-trow__glyph");
            row.Add(glyph);
            row.Add(MixerUi.Text("", "mxp-trow__name"));
            row.Add(MakeJumps(row));
            row.RegisterCallback<PointerDownEvent>(evt => OnTreePointerDown(row, evt));
            return row;
        }

        private void BindTreeRow(VisualElement element, int index)
        {
            var item = TreeRow(index);
            if (item == null) return;
            bool recent = item.Path == RecentPath, favourites = item.Path == FavouritesPath;
            var favourite = FavouriteOf(item);
            float indent = item.Depth * 12f;
            element.Q<MixerIndent>(className: "mxp-trow__indent").Set(indent, item.Depth, 12f, 8f);
            var chevron = element.Q(className: "mxp-trow__chevron");
            chevron.style.visibility = item.HasChildren ? Visibility.Visible : Visibility.Hidden;
            chevron.EnableInClassList("mxp-trow__chevron--open", item.Expanded);
            var icon = element.Q<Image>(className: "mxp-trow__icon");
            var glyph = element.Q<VectorIcon>(className: "mxp-trow__glyph");
            bool vector = recent || favourites || (favourite != null && favourite.IsSearch);
            MixerUi.Show(icon, !vector);
            MixerUi.Show(glyph, vector);
            if (vector) glyph.Glyph = recent ? IconGlyph.Clock : favourites ? IconGlyph.StarFilled : IconGlyph.Search;
            else icon.image = item.IsFolder || favourite == null ? FolderIcon(item.Expanded, item.Empty) : AssetDatabase.GetCachedIcon(item.Path);
            element.Q<Label>(className: "mxp-trow__name").text = item.Name;
            bool current = favourite != null
                ? favourite.IsSearch && Searching && searchOptions.For(search).SameAs(favourite.query, favourite.regex, favourite.matchCase)
                : !Searching && (recent ? showRecent : !showRecent && item.Path == folder);
            element.EnableInClassList("mxp-trow--current", current);
            element.EnableInClassList("mxp-trow--root", item.Depth == 0);
            element.EnableInClassList("mxp-trow--favourite", favourite != null);
            element.EnableInClassList("mxp-trow--drop", dropFolder != null && item.Path == dropFolder);
            element.tooltip = recent ? "The assets used lately: selected or opened, anywhere in the editor"
                : favourites ? "Folders, assets and searches kept at hand: right-click one, drag assets here, or the star in the search field"
                : favourite != null ? (favourite.IsSearch ? "Search: " + favourite.query + (favourite.regex ? " (regular expression)" : "") : favourite.AssetPath)
                : item.Depth == 1 && packageNames.ContainsKey(item.Path) ? item.Path : string.Empty;
            BindMatches(element, item, true, indent);
        }

        private void OnTreePointerDown(VisualElement element, PointerDownEvent evt)
        {
            var item = TreeRow(tree.ItemOf(element));
            if (item == null) return;
            root.Focus();
            if (evt.button != 0) return;
            if (item.Path == RecentPath) { ShowRecent(); return; }
            if (item.Path == FavouritesPath) { favouritesFolded = !favouritesFolded; treeDirty = true; RebuildNow(); return; }
            if (FavouriteOf(item) is ProjectFavourites.Entry favourite)
            {
                // A favourite asset may be dragged where it goes, as from the list; a saved search runs at once.
                if (favourite.IsSearch) OpenFavourite(favourite);
                else RowPress.ClickOrDrag(element, evt, () => OpenFavourite(favourite), () => AssetDatabase.LoadMainAssetAtPath(favourite.AssetPath));
                return;
            }
            // As Unity's tree: a click opens the folder on the right, a double click folds or unfolds it here.
            if (evt.clickCount == 2 && item.HasChildren) { ToggleTree(item.Path, !item.Expanded, evt.altKey); return; }
            Navigate(item.Path);
        }

        internal static Texture FolderIcon(bool open, bool empty = false) =>
            EditorGUIUtility.IconContent(empty ? "FolderEmpty Icon" : open ? "FolderOpened Icon" : "Folder Icon").image;

        // ---- The right pane -----------------------------------------------------------------------------------------

        private void RebuildContent()
        {
            rows.Clear();
            if (!Searching) StopContentSearch();
            if (Searching) BuildSearchRows();
            else if (showRecent) BuildRecentRows();
            else if (folder == PackagesPath) AddItems(PackageItems(), 0);
            else AddItems(ProjectFiles.Children(folder, sort, kinds), 0);
            InsertPending();
            rowIndex.Clear();
            for (int i = 0; i < rows.Count; i++) if (!rows[i].IsHeading) rowIndex[rows[i].Path] = i;
            bool hadMatches = shown != null;
            UpdateShown();
            // What lit up and is no longer shown (another folder, another search) is not what Delete or Copy act on.
            picked.RemoveWhere(p => !rowIndex.ContainsKey(p));
            content.SetItemCount(rows.Count, keepAtEnd: false);
            content.RefreshRows();
            // The tree's chips leave out what the right pane now lists.
            if (shown != null || hadMatches) tree.RefreshRows();
            if (GridMode) LayOutGrid();
            searchOptions?.ShowState(contentsTooSlow);
            bool empty = rows.Count == 0;
            MixerUi.Show(emptyLabel, empty);
            if (empty)
                emptyLabel.text = Searching ? (searchOptions?.For(search).Error is string error ? "Invalid regular expression: " + error
                        : contentsTooSlow || searchOptions != null && searchOptions.For(search).TooSlow ? SearchPattern.TooSlowMessage
                        : AssetContentIndex.Building ? "Nothing yet: the assets' contents are still being read." : "Nothing matches “" + search.Trim() + "”.")
                    : showRecent ? "The assets you select or open show here."
                    : kinds != ProjectKinds.None ? "Nothing of the kinds the filter keeps." : "This folder is empty.";
        }

        private List<ProjectItem> PackageItems()
        {
            var items = new List<ProjectItem>();
            foreach (var (path, name) in ProjectFiles.Packages())
            {
                var item = ProjectFiles.Item(path);
                item.Name = name;
                item.IsFolder = true;
                items.Add(item);
            }
            return items;
        }

        private void AddItems(List<ProjectItem> items, int depth)
        {
            foreach (var item in items)
            {
                item.Depth = depth;
                // The grid shows the open folder's own contents; the list unfolds folders in place. Both unfold a file to
                // its sub-assets.
                item.Expanded = contentOpenSet.Contains(item.Path) && (item.HasSubAssets || (!GridMode && item.IsFolder && item.HasChildren));
                rows.Add(item);
                if (!item.Expanded) continue;
                if (item.IsFolder) AddItems(ProjectFiles.Children(item.Path, sort, kinds), depth + 1);
                else rows.AddRange(ProjectFiles.SubAssets(item.Path, depth + 1));
            }
        }

        private void BuildRecentRows()
        {
            string section = null;
            var today = DateTime.Now.Date;
            foreach (var (path, when) in RecentAssets.List())
            {
                var item = ProjectFiles.Item(path);
                if (!ProjectFiles.Keeps(kinds, item)) continue;
                item.Used = when;
                string heading = RecentHeading(when, today);
                if (heading != section) { rows.Add(Heading(heading)); section = heading; }
                rows.Add(item);
            }
        }

        private static string[] Words(string query) => query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        // The query as it is now, searched on a worker when that is not done yet: the rows come at the next tick then.
        private void RequestRebuild()
        {
            if (!Searching || ContentsSearched()) RebuildNow();
            else dirty = true;
        }

        /// <summary>Shows a search still going on at once (tests).</summary>
        internal void FinishSearch() { if (dirty) RebuildNow(); }

        // The query's words without Unity's filters ("t:", "l:"), or the expression: what assets are searched for inside.
        private static SearchPattern ContentPattern(SearchPattern pattern) => pattern.IsRegex
            // Its own expression: one too slow for a long value inside an asset still finds file names.
            ? new SearchPattern(pattern.Text, true, pattern.MatchCase) : new SearchPattern(string.Join(" ", Words(pattern.Text).Where(w => w.IndexOf(':') < 0)), false, pattern.MatchCase);

        // The search of the assets' contents, made ahead of the rebuild that shows it and kept while the query and the index stay.
        private Task<List<AssetContentIndex.Hit>> ahead;
        private CancellationTokenSource aheadStop;
        private SearchPattern aheadPattern;
        private bool contentsTooSlow;
        private (string text, bool regex, bool matchCase, SearchScope scope, string folder, int limit, int index) aheadFor;

        private (string, bool, bool, SearchScope, string, int, int) ContentQuery(SearchPattern contents) =>
            (contents.Text, contents.IsRegex, contents.MatchCase, scope, ScopeFolder, Filtering ? int.MaxValue : InsideLimit, AssetContentIndex.Generation);

        // Whether the contents were searched for the query as it is now; starts it when not.
        private bool ContentsSearched()
        {
            var pattern = searchOptions != null ? searchOptions.For(search) : new SearchPattern(search, false, false);
            if (pattern.Error != null) return true;
            var contents = ContentPattern(pattern);
            if (!contents.IsRegex && contents.Text.Length < 2) return true;
            // Imports since are read before an earlier answer is taken for the current one: the rows come again once they are.
            AssetContentIndex.Refresh();
            var query = ContentQuery(contents);
            if (ahead != null && aheadFor.Equals(query)) return ahead.IsCompleted;
            StopContentSearch();
            aheadFor = query;
            aheadPattern = contents;
            aheadStop = new CancellationTokenSource();
            var where = scope; string folder = ScopeFolder;
            ahead = AssetContentIndex.SearchAsync(contents, path => InScope(path, where, folder), aheadFor.limit, aheadStop.Token);
            return false;
        }

        private void StopContentSearch()
        {
            aheadStop?.Cancel();
            aheadStop = null;
            ahead = null;
        }

        private List<AssetContentIndex.Hit> ContentHits(SearchPattern contents)
        {
            AssetContentIndex.Refresh();
            if (ahead == null || ahead.Status != TaskStatus.RanToCompletion || !aheadFor.Equals(ContentQuery(contents)))
            {
                StopContentSearch();
                aheadFor = ContentQuery(contents);
                aheadPattern = contents;
                ahead = Task.FromResult(AssetContentIndex.Search(contents, InScope, aheadFor.limit));
            }
            contentsTooSlow = aheadPattern.TooSlow;
            return ahead.Result;
        }

        // Names first (Unity's search: t:Material and the other filters work; a regular expression is matched against
        // the file names), then what assets hold inside.
        private void BuildSearchRows()
        {
            var pattern = searchOptions != null ? searchOptions.For(search) : new SearchPattern(search, false, false);
            // What a previous query kept is no longer what the tree dims by.
            matches = null;
            contentsTooSlow = false;
            if (pattern.Error != null) return;
            string query = pattern.Text;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var names = new List<ProjectItem>();
            // A filter on: every result, past the lines listed, for the tree to dim the folders holding none.
            var found = Filtering ? new List<string>() : null;
            void Found(string path) { if (found != null && !string.IsNullOrEmpty(path) && FolderMatches.IsKept(path, kinds)) found.Add(path); }
            void Add(string path)
            {
                if (string.IsNullOrEmpty(path) || names.Count >= NameLimit || !seen.Add(path)) return;
                var item = ProjectFiles.Item(path);
                if (!item.IsFolder && !ProjectFiles.Keeps(kinds, item)) return;
                names.Add(item);
            }
            // The words of the query (Unity's "t:" and "l:" filters left out): matched with the case, searched in contents.
            var parts = Words(query);
            var words = parts.Where(w => w.IndexOf(':') < 0).ToList();
            var filters = pattern.IsRegex ? new List<string>() : parts.Where(w => w.IndexOf(':') >= 0).ToList();
            if (pattern.IsRegex)
            {
                foreach (string path in AssetDatabase.GetAllAssetPaths())
                {
                    if (names.Count >= NameLimit && found == null) break;
                    if (!InScope(path)) continue;
                    if (pattern.Matches(System.IO.Path.GetFileName(path))) { Add(path); Found(path); }
                }
            }
            else
            {
                string[] guids;
                var roots = ScopeRoots();
                try { guids = roots == null ? AssetDatabase.FindAssets(query) : roots.Length == 0 ? Array.Empty<string>() : AssetDatabase.FindAssets(query, roots); }
                catch (Exception) { guids = Array.Empty<string>(); }
                foreach (string guid in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    // Unity's search ignores the case: Match case keeps the names holding each word as typed.
                    if (pattern.MatchCase && !words.All(w => System.IO.Path.GetFileName(path).IndexOf(w, StringComparison.Ordinal) >= 0)) continue;
                    Add(path);
                    Found(path);
                }
            }
            ProjectFiles.Sort(names, sort);
            var contents = ContentPattern(pattern);
            var inside = new List<ProjectItem>();
            if (pattern.IsRegex || contents.Text.Length >= 2)
            {
                // The query's filters (l:, t:) hold for what assets hold inside too: only the assets they keep.
                HashSet<string> filtered = null;
                if (filters.Count > 0)
                {
                    filtered = new HashSet<string>(StringComparer.Ordinal);
                    var roots = ScopeRoots();
                    try { foreach (string guid in roots == null ? AssetDatabase.FindAssets(string.Join(" ", filters)) : roots.Length == 0 ? Array.Empty<string>() : AssetDatabase.FindAssets(string.Join(" ", filters), roots)) filtered.Add(AssetDatabase.GUIDToAssetPath(guid)); }
                    catch (Exception) { }
                }
                // A filter on: every hit, past the lines listed, for the tree.
                foreach (var hit in ContentHits(contents))
                {
                    if (filtered != null && !filtered.Contains(hit.Path)) continue;
                    Found(hit.Path);
                    if (seen.Contains(hit.Path) || inside.Count >= InsideLimit) continue;
                    var item = ProjectFiles.Item(hit.Path);
                    if (!ProjectFiles.Keeps(kinds, item)) continue;
                    item.MatchLabel = hit.Label;
                    item.MatchValue = hit.Value;
                    inside.Add(item);
                }
                ProjectFiles.Sort(inside, sort);
            }
            matches = found != null ? new FolderMatches(found) : null;
            if (names.Count > 0)
            {
                rows.Add(Heading("Names · " + names.Count + (names.Count >= NameLimit ? "+" : "")));
                rows.AddRange(names);
            }
            if (inside.Count > 0 || ((pattern.IsRegex || contents.Text.Length >= 2) && AssetContentIndex.Building))
            {
                rows.Add(Heading("Inside assets · " + inside.Count + (inside.Count >= InsideLimit ? "+" : "") + (AssetContentIndex.Building ? " · still reading " + AssetContentIndex.Progress : "")));
                rows.AddRange(inside);
            }
        }

        // Rows with a second line: a search's (where it is, what matched), the recent ones (where).
        private int ContentSpan(int index)
        {
            var item = Row(index);
            if (item == null || item.IsHeading) return 1;
            return Searching || showRecent ? 2 : 1;
        }

        private VisualElement MakeContentRow()
        {
            var row = MixerUi.Box("mxp-row");
            row.Add(new MixerIndent("mxp-row__indent"));
            row.Add(MixerUi.Icon(IconGlyph.Chevron, "", null, evt =>
            {
                var item = Row(content.ItemOf(row));
                if (item != null && ((item.IsFolder && item.HasChildren) || item.HasSubAssets)) SetUnfolded(item.Path, !item.Expanded, evt.altKey && item.IsFolder);
                evt.StopPropagation();
            }, "mxp-row__chevron"));
            var picture = MixerUi.Box("mxp-row__picture", PickingMode.Ignore);
            var icon = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            icon.AddToClassList("mxp-row__icon");
            picture.Add(icon);
            row.Add(picture);
            var body = MixerUi.Box("mxp-row__body", PickingMode.Ignore);
            row.Add(body);
            var line = MixerUi.Box("mxp-row__line", PickingMode.Ignore);
            body.Add(line);
            line.Add(MixerUi.Text("", "mxp-row__name"));
            line.Add(MixerUi.Text("", "mxp-row__ext"));
            var chip = MixerUi.Text("new", "mxp-new");
            chip.tooltip = "Added in the last 24 hours";
            chip.pickingMode = PickingMode.Position;
            line.Add(chip);
            var rename = new TextField();
            rename.AddToClassList("mxp-row__rename");
            MixerUi.Show(rename, false);
            line.Add(rename);
            line.Add(MixerUi.Spacer());
            line.Add(MakeJumps(row));
            var date = MixerUi.Text("", "mxp-row__date");
            date.pickingMode = PickingMode.Position;
            line.Add(date);
            line.Add(MixerUi.Icon(IconGlyph.Target, "Where it is used: in the open scenes and by other assets", null, evt =>
            {
                var item = Row(content.ItemOf(row));
                if (item != null && !item.IsHeading && !item.IsFolder) ShowUsages(item.Path);
                evt.StopPropagation();
            }, "mxp-row__target"));
            var line2 = MixerUi.Box("mxp-row__line2", PickingMode.Ignore);
            line2.Add(MixerUi.Text("", "mxp-row__match"));
            line2.Add(MixerUi.Text("", "mxp-row__detail"));
            body.Add(line2);
            row.RegisterCallback<PointerDownEvent>(evt => OnRowPointerDown(row, evt));
            rename.RegisterCallback<FocusOutEvent>(_ => CommitRename(rename, true));
            rename.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) { CommitRename(rename, true); evt.StopPropagation(); }
                else if (evt.keyCode == KeyCode.Escape) { CommitRename(rename, false); evt.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            return row;
        }

        private void BindContentRow(VisualElement element, int index)
        {
            var item = Row(index);
            if (item == null) return;
            var chevron = element.Q(className: "mxp-row__chevron");
            var picture = element.Q(className: "mxp-row__picture");
            var icon = element.Q<Image>(className: "mxp-row__icon");
            var name = element.Q<Label>(className: "mxp-row__name");
            var ext = element.Q<Label>(className: "mxp-row__ext");
            var chip = element.Q(className: "mxp-new");
            var rename = element.Q<TextField>(className: "mxp-row__rename");
            var date = element.Q<Label>(className: "mxp-row__date");
            var target = element.Q(className: "mxp-row__target");
            var line2 = element.Q(className: "mxp-row__line2");
            var match = element.Q<Label>(className: "mxp-row__match");
            var detail = element.Q<Label>(className: "mxp-row__detail");
            bool heading = item.IsHeading;
            element.EnableInClassList("mxp-row--heading", heading);
            element.EnableInClassList("mxp-row--cut", !heading && cutPaths.Contains(item.Path));
            name.text = item.Name;
            MixerUi.Show(chevron, !heading);
            MixerUi.Show(picture, !heading);
            if (heading)
            {
                element.Q<MixerIndent>(className: "mxp-row__indent").Set(0f, 0, 14f, 9f);
                foreach (var e in new[] { ext, chip, rename, date, target, line2 }) MixerUi.Show(e, false);
                MixerUi.Show(name, true);
                element.RemoveFromClassList("mxp-row--picked");
                element.RemoveFromClassList("mxp-row--cursor");
                element.RemoveFromClassList("mxp-row--drop");
                BindMatches(element, item, false, 0f);
                return;
            }
            bool tall = ContentSpan(index) > 1;
            element.EnableInClassList("mxp-row--tall", tall);
            float indent = item.Depth * 14f;
            element.Q<MixerIndent>(className: "mxp-row__indent").Set(indent, item.Depth, 14f, 9f);
            chevron.style.visibility = (item.IsFolder && item.HasChildren) || item.HasSubAssets ? Visibility.Visible : Visibility.Hidden;
            chevron.EnableInClassList("mxp-row__chevron--open", item.Expanded);
            icon.image = IconOf(item);
            // A sub-asset says what it is beside its name (Mesh, Material, AnimationClip).
            ext.text = item.IsFolder ? string.Empty : item.IsSubAsset ? "  " + (item.SubAsset != null ? ObjectNames.NicifyVariableName(item.SubAsset.GetType().Name) : "") : item.Extension;
            element.EnableInClassList("mxp-row--subasset", item.IsSubAsset);
            MixerUi.Show(chip, item.IsNew);
            MixerUi.Show(date, !item.IsSubAsset && !IsPending(item));
            date.text = DateText(item);
            date.tooltip = item.Added == default ? string.Empty
                : "Added " + item.Added.ToLocalTime().ToString("g") + "\nModified " + item.Modified.ToLocalTime().ToString("g") + (item.Used != default ? "\nUsed " + item.Used.ToLocalTime().ToString("g") : "");
            MixerUi.Show(target, !item.IsFolder && !item.IsSubAsset && !IsPending(item));
            target.EnableInClassList("mxp-row__target--on", usagePath == item.Path);
            target.EnableInClassList("mxp-row__target--busy", usageBusy && usagePath == item.Path);
            element.EnableInClassList("mxp-row--picked", picked.Contains(item.Path));
            element.EnableInClassList("mxp-row--cursor", item.Path == cursor);
            element.EnableInClassList("mxp-row--drop", item.IsFolder && dropFolder != null && item.Path == dropFolder);
            element.EnableInClassList("mxp-row--odd", index % 2 == 1);
            element.EnableInClassList("mxp-row--folder", item.IsFolder);
            element.EnableInClassList("mxp-row--ping", pingPath != null && item.Path == pingPath);
            MixerUi.Show(line2, tall);
            if (tall)
            {
                MixerUi.Show(match, item.MatchLabel != null);
                match.text = item.MatchLabel ?? string.Empty;
                detail.text = Detail(item);
            }
            bool renaming = renamingPath != null && item.Path == renamingPath;
            MixerUi.Show(name, !renaming);
            MixerUi.Show(ext, !renaming && !item.IsFolder);
            MixerUi.Show(rename, renaming);
            var previous = rename.userData as string;
            rename.userData = renaming ? item.Path : null;
            if (renaming && previous != item.Path)
            {
                rename.SetValueWithoutNotify(item.Name);
                rename.schedule.Execute(() => { rename.Q(TextField.textInputUssName)?.Focus(); rename.SelectAll(); }).StartingIn(10);
            }
            BindMatches(element, item, false, indent);
        }

        private string DateText(ProjectItem item)
        {
            if (item.IsSubAsset) return string.Empty;
            if (showRecent && !Searching) return ProjectFiles.Ago(item.Used);
            return ProjectFiles.Ago(sort == ProjectSort.Added ? item.Added : item.Modified);
        }

        private string Detail(ProjectItem item)
        {
            string where = ParentOf(item.Path) ?? string.Empty;
            if (where.StartsWith(PackagesPath + "/", StringComparison.Ordinal))
            {
                foreach (var pair in packageNames)
                    if (where == pair.Key || where.StartsWith(pair.Key + "/", StringComparison.Ordinal)) { where = pair.Value + where.Substring(pair.Key.Length); break; }
            }
            return item.MatchLabel != null ? item.MatchValue + "  ·  " + where : where;
        }

        // "Material · 12 KB", "Folder".
        private static string KindAndSize(ProjectItem item)
        {
            if (item.IsFolder) return "Folder";
            if (item.IsSubAsset) return item.SubAsset != null ? ObjectNames.NicifyVariableName(item.SubAsset.GetType().Name) + " in " + System.IO.Path.GetFileName(item.AssetPath) : string.Empty;
            var type = AssetDatabase.GetMainAssetTypeAtPath(item.Path);
            return (type != null ? ObjectNames.NicifyVariableName(type.Name) : "File") + (item.Size > 0 ? "  ·  " + MixerUi.Bytes(item.Size) : "");
        }

        private static Texture IconOf(ProjectItem item)
        {
            // An asset being named before it exists: the icon Unity's create item gave.
            if (item.Tag is UnityCreateFlow.Pending made)
                return made.Icon != null ? made.Icon : item.IsFolder ? FolderIcon(false, true) : EditorGUIUtility.IconContent("DefaultAsset Icon").image;
            if (item.IsFolder) return FolderIcon(item.Expanded, !item.HasChildren);
            if (item.IsSubAsset) return item.SubAsset != null ? AssetPreview.GetMiniThumbnail(item.SubAsset) : null;
            return AssetDatabase.GetCachedIcon(item.Path) ?? EditorGUIUtility.IconContent("DefaultAsset Icon").image;
        }

        // A picture of the asset (a material's ball, a texture, a model) once Unity made one; its icon meanwhile.
        private Texture PreviewOf(ProjectItem item)
        {
            if (item.IsFolder || IsPending(item)) return IconOf(item);
            if (previewCache.TryGetValue(item.Path, out var cached) && cached != null) return cached;
            // Known to have no picture (Unity made none): its icon, without loading it again.
            if (noPreview.Contains(item.Path)) return IconOf(item);
            var asset = item.IsSubAsset ? item.SubAsset : AssetDatabase.LoadMainAssetAtPath(item.Path);
            if (asset == null) return IconOf(item);
            var preview = AssetPreview.GetAssetPreview(asset);
            if (preview != null) { Keep(item.Path, preview); return preview; }
            if (AssetPreview.IsLoadingAssetPreview(asset.GetInstanceID()))
            {
                previewsWaiting = true;
                waitingPreviews[item.Path] = asset.GetInstanceID();
            }
            else noPreview.Add(item.Path);
            return IconOf(item);
        }

        // At most this many previews are remembered by path (Unity's own cache holds the textures).
        private const int PreviewsKept = 4096;
        private readonly Dictionary<string, int> waitingPreviews = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> noPreview = new HashSet<string>(StringComparer.Ordinal);

        private void Keep(string path, Texture preview)
        {
            if (previewCache.Count >= PreviewsKept) previewCache.Clear();
            previewCache[path] = preview;
        }

        // Only the tiles whose preview came are given it (the grid is not bound again); a preview Unity stopped making
        // leaves the icon, and is not asked again until the asset changes.
        private void PollPreviews()
        {
            if (!GridMode || !previewsWaiting) return;
            double now = EditorApplication.timeSinceStartup;
            if (now - lastPreviewPoll < 0.25) return;
            lastPreviewPoll = now;
            previewsWaiting = false;
            foreach (var tile in grid.Rows)
            {
                if (tile.resolvedStyle.display == DisplayStyle.None || !(tile.userData is int index)) continue;
                var item = Row(index);
                if (item == null || !waitingPreviews.TryGetValue(item.Path, out int id)) continue;
                var asset = EditorUtility.InstanceIDToObject(id);
                var preview = asset != null ? AssetPreview.GetAssetPreview(asset) : null;
                if (preview != null)
                {
                    Keep(item.Path, preview);
                    waitingPreviews.Remove(item.Path);
                    var image = tile.Q<Image>(className: "mxp-tile__image");
                    if (image != null) image.image = preview;
                }
                else if (asset == null || !AssetPreview.IsLoadingAssetPreview(id))
                {
                    waitingPreviews.Remove(item.Path);
                    noPreview.Add(item.Path);
                }
                else previewsWaiting = true;
            }
            // Previews asked for tiles scrolled away are asked again when shown.
            if (!previewsWaiting) waitingPreviews.Clear();
        }


        // ---- Folding in place -----------------------------------------------------------------------------------------

        private void SetUnfolded(string path, bool open, bool recursive)
        {
            if (open) contentOpenSet.Add(path); else contentOpenSet.Remove(path);
            if (recursive)
                foreach (string sub in ProjectFiles.FoldersBelow(path, UnfoldLimit)) { if (open) contentOpenSet.Add(sub); else contentOpenSet.Remove(sub); }
            RebuildNow();
        }

        /// <summary>Unfolds every folder below the open one (as IntelliJ's Expand All), the first <see cref="UnfoldLimit"/>.</summary>
        internal void UnfoldAll()
        {
            if (Searching || showRecent || GridMode) return;
            var below = new List<string>();
            if (folder == PackagesPath)
            {
                foreach (string package in packageNames.Keys)
                {
                    if (below.Count >= UnfoldLimit) break;
                    below.Add(package);
                    below.AddRange(ProjectFiles.FoldersBelow(package, UnfoldLimit - below.Count));
                }
            }
            else below = ProjectFiles.FoldersBelow(folder, UnfoldLimit);
            contentOpenSet.UnionWith(below);
            if (below.Count >= UnfoldLimit) toasts.Show("Unfolded the first " + UnfoldLimit.ToString("N0") + " folders.");
            RebuildNow();
        }

        /// <summary>Folds every folder below the open one.</summary>
        internal void FoldAll()
        {
            string prefix = folder == PackagesPath ? PackagesPath + "/" : folder + "/";
            contentOpenSet.RemoveWhere(p => p.StartsWith(prefix, StringComparison.Ordinal));
            RebuildNow();
        }

        // ---- The path bar -----------------------------------------------------------------------------------------------

        private VisualElement BuildPathBar()
        {
            var bar = MixerUi.Box("mxp-pathbar");
            crumbs = MixerUi.Box("mxp-crumbs");
            bar.Add(crumbs);
            bar.Add(MixerUi.Spacer());
            unfoldButton = MixerUi.Icon(IconGlyph.UnfoldAll, "Unfold all (Alt+click a folder's arrow: that folder and all below it)", UnfoldAll, "mxp-tool");
            bar.Add(unfoldButton);
            foldButton = MixerUi.Icon(IconGlyph.FoldAll, "Fold all", FoldAll, "mxp-tool");
            bar.Add(foldButton);
            return bar;
        }

        private void RebuildPathBar()
        {
            if (crumbs == null) return;
            crumbs.Clear();
            bool folders = !Searching && !showRecent && !GridMode;
            unfoldButton.SetEnabled(folders);
            foldButton.SetEnabled(folders);
            if (Searching)
            {
                AddCrumbGlyph(IconGlyph.Search);
                // Where the search looks, a click away from changing it (Unity's search scopes).
                var scopeButton = new Button { text = string.Empty, tooltip = "Where to search: everywhere, Assets, packages or the open folder" };
                scopeButton.AddToClassList("mxp-crumb");
                scopeButton.AddToClassList("mxp-crumb--current");
                scopeButton.AddToClassList("mxp-scope");
                scopeButton.Add(MixerUi.Text(ScopeName(), "mxp-scope__text"));
                var chevron = new VectorIcon(IconGlyph.Chevron) { pickingMode = PickingMode.Ignore };
                chevron.AddToClassList("mxp-scope__chevron");
                scopeButton.Add(chevron);
                MixerUi.Press(scopeButton, () => ShowScopeMenu(scopeButton));
                crumbs.Add(scopeButton);
                return;
            }
            if (showRecent)
            {
                AddCrumbGlyph(IconGlyph.Clock);
                crumbs.Add(MixerUi.Text("Recent", "mxp-crumb mxp-crumb--current"));
                return;
            }
            var parts = new List<string>();
            for (string p = folder; !string.IsNullOrEmpty(p); p = ParentOf(p)) parts.Add(p);
            parts.Reverse();
            for (int i = 0; i < parts.Count; i++)
            {
                string path = parts[i];
                if (i > 0)
                {
                    var separator = new VectorIcon(IconGlyph.Chevron);
                    separator.AddToClassList("mxp-crumb__separator");
                    crumbs.Add(separator);
                }
                string label = packageNames.TryGetValue(path, out var display) ? display : System.IO.Path.GetFileName(path);
                bool last = i == parts.Count - 1;
                var crumb = new Button { text = label, tooltip = path };
                crumb.AddToClassList("mxp-crumb");
                if (last) crumb.AddToClassList("mxp-crumb--current");
                MixerUi.Press(crumb, () => Navigate(path));
                crumbs.Add(crumb);
            }
        }

        private void AddCrumbGlyph(IconGlyph glyph)
        {
            var icon = new VectorIcon(glyph);
            icon.AddToClassList("mxp-crumb__glyph");
            crumbs.Add(icon);
        }
    }
}
