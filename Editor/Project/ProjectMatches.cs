using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// Where the files a filter keeps are, by folder: how many each folder holds (itself and below), its own, and its
    /// folders that lead to some. Made once per filter and project change (the folders' rows only look it up), from Unity's
    /// list of the project's paths: nothing is read from the disk or loaded.
    /// </summary>
    internal sealed class FolderMatches
    {
        private readonly Dictionary<string, int> below = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> own = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> folders = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly HashSet<string> files = new HashSet<string>(StringComparer.Ordinal);
        // The lists put in name order so far: only those asked for are (a folder of thousands of textures may never be).
        private readonly HashSet<List<string>> sorted = new HashSet<List<string>>();

        /// <summary>The files kept, in all.</summary>
        public int Count { get; private set; }

        /// <summary>Indexes these files (asset paths, folders left out).</summary>
        public FolderMatches(IEnumerable<string> files)
        {
            foreach (string file in files)
            {
                string parent = ParentOf(file);
                if (parent == null || !this.files.Add(file)) continue;
                if (!own.TryGetValue(parent, out var list)) own[parent] = list = new List<string>();
                list.Add(file);
                Count++;
            }
            // Each folder holding files adds their count to itself and every folder above it (once per folder, not per
            // file); a folder seen for the first time is listed in its parent.
            foreach (var pair in own)
            {
                int count = pair.Value.Count;
                for (string child = pair.Key; child != null; )
                {
                    below.TryGetValue(child, out int n);
                    below[child] = n + count;
                    string up = ParentOf(child);
                    if (up != null && n == 0)
                    {
                        if (!folders.TryGetValue(up, out var children)) folders[up] = children = new List<string>();
                        children.Add(child);
                    }
                    child = up;
                }
            }
        }

        /// <summary>How many kept files the folder holds, itself and below.</summary>
        public int Below(string folder) => folder != null && below.TryGetValue(folder, out int n) ? n : 0;

        /// <summary>Whether the folder holds a kept file, itself or below.</summary>
        public bool Holds(string folder) => Below(folder) > 0;

        /// <summary>Whether the filter keeps this file.</summary>
        public bool Contains(string file) => file != null && files.Contains(file);

        /// <summary>How many kept files are right in the folder.</summary>
        public int OwnCount(string folder) => own.TryGetValue(folder, out var list) ? list.Count : 0;

        /// <summary>The kept files right in the folder, by name.</summary>
        public IReadOnlyList<string> Own(string folder) => Sorted(own, folder);

        /// <summary>The folder's folders holding kept files, by name.</summary>
        public IReadOnlyList<string> Folders(string folder) => Sorted(folders, folder);

        /// <summary>
        /// The folders to open below <paramref name="folder"/> (itself included) for every kept file there to be shown: with
        /// <paramref name="toFiles"/> each folder holding one (a list that shows files), else only those leading to another
        /// such folder (the folder tree, which shows folders). Nearest first, at most <paramref name="limit"/> folders and
        /// the folders holding <paramref name="maxFiles"/> kept files; at most four times that many folders are looked at
        /// (a folder of thousands of folders), <paramref name="cut"/> telling some were left.
        /// </summary>
        public List<string> FoldersToOpen(string folder, bool toFiles, int limit, out bool cut, int maxFiles = int.MaxValue)
        {
            int files = 0;
            var result = new List<string>();
            var queue = new Queue<string>();
            int budget = limit * 4, looked = 0;
            if (Holds(folder)) { queue.Enqueue(folder); looked++; }
            cut = false;
            while (queue.Count > 0)
            {
                if (result.Count >= limit || files >= maxFiles) { cut = true; break; }
                string next = queue.Dequeue();
                // Not put in name order: the order of the opening does not show.
                folders.TryGetValue(next, out var children);
                if (toFiles || (children != null && children.Count > 0)) { result.Add(next); files += OwnCount(next); }
                if (children == null) continue;
                foreach (string child in children)
                {
                    if (looked >= budget) { cut = true; break; }
                    queue.Enqueue(child);
                    looked++;
                }
            }
            return result;
        }

        private IReadOnlyList<string> Sorted(Dictionary<string, List<string>> lists, string folder)
        {
            if (folder == null || !lists.TryGetValue(folder, out var list)) return Array.Empty<string>();
            if (sorted.Add(list)) list.Sort((a, b) => EditorUtility.NaturalCompare(Name(a), Name(b)));
            return list;
        }

        private static string Name(string path) => path.Substring(path.LastIndexOf('/') + 1);

        internal static string ParentOf(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash > 0 ? path.Substring(0, slash) : null;
        }

        // ---- The project's files of some kinds ------------------------------------------------------------------------
        //
        // Every file of Assets and the packages with its kind, read once from Unity's list of the project's paths, then kept
        // up to date from the imports, moves and deletions the asset postprocessor names (a project change no import explains
        // reads it all again); what each filter keeps is made from it once, until the next change.

        private static Dictionary<string, Entry> kinds;
        private static readonly Dictionary<ProjectKinds, FolderMatches> made = new Dictionary<ProjectKinds, FolderMatches>();
        private static bool watching, explained;

        // A path's kind from its name, and whether the asset database was asked that it is no folder ("Walk.anim" may be
        // one): asked once, the first time a filter keeps it (asking for every path at once takes a few hundred ms).
        private struct Entry
        {
            public ProjectKinds Kind;
            public bool Checked;
        }

        /// <summary>How long the last <see cref="OfKinds"/> that read or made something took, in milliseconds (measures).</summary>
        internal static double LastMilliseconds { get; private set; }

        /// <summary>
        /// The project's files (Assets and the packages) of these kinds, kept until the project changes. The kind comes from
        /// the extension, as the window's filter reads it; folders are never files, whatever their name.
        /// </summary>
        public static FolderMatches OfKinds(ProjectKinds kept)
        {
            if (!watching)
            {
                watching = true;
                EditorApplication.projectChanged += () =>
                {
                    if (!explained) Forget();
                    explained = false;
                };
            }
            if (kinds != null && made.TryGetValue(kept, out var known)) return known;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (kinds == null)
            {
                kinds = new Dictionary<string, Entry>(StringComparer.Ordinal);
                foreach (string path in AssetDatabase.GetAllAssetPaths())
                    if (InProject(path)) kinds[path] = new Entry { Kind = KindOf(path) };
            }
            var files = new List<string>();
            List<string> folders = null;
            var checkedNow = new List<string>();
            foreach (var pair in kinds)
            {
                if (kept != ProjectKinds.None && (kept & pair.Value.Kind) == 0) continue;
                if (!pair.Value.Checked)
                {
                    checkedNow.Add(pair.Key);
                    if (AssetDatabase.IsValidFolder(pair.Key)) { (folders ??= new List<string>()).Add(pair.Key); continue; }
                }
                files.Add(pair.Key);
            }
            foreach (string path in checkedNow) kinds[path] = new Entry { Kind = kinds[path].Kind, Checked = true };
            if (folders != null) foreach (string path in folders) kinds.Remove(path);
            var matches = new FolderMatches(files);
            made[kept] = matches;
            LastMilliseconds = watch.Elapsed.TotalMilliseconds;
            return matches;
        }

        private static bool InProject(string path) => path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal);

        private static ProjectKinds KindOf(string path)
        {
            int slash = path.LastIndexOf('/'), dot = path.LastIndexOf('.');
            return ProjectFiles.KindOfExtension(dot > slash ? path.Substring(dot) : string.Empty);
        }

        /// <summary>Follows what the asset postprocessor names: the files' kinds kept, what each filter keeps made again.</summary>
        internal static void Changed(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            explained = true;
            if (kinds == null) return;
            made.Clear();
            // A folder moved or deleted (or a path not known to be a file): what it held is read again with the rest, so
            // nothing stays at its old paths (rare; a file is followed alone).
            foreach (string path in moved) if (AssetDatabase.IsValidFolder(path)) { Forget(); return; }
            foreach (string path in deleted.Concat(movedFrom))
            {
                if (!InProject(path)) continue;
                if (!kinds.TryGetValue(path, out var entry) || !entry.Checked) { Forget(); return; }
                kinds.Remove(path);
            }
            foreach (string path in imported.Concat(moved))
            {
                if (!InProject(path)) continue;
                if (AssetDatabase.IsValidFolder(path)) kinds.Remove(path);
                else kinds[path] = new Entry { Kind = KindOf(path), Checked = true };
            }
        }

        /// <summary>Whether the filter keeps the file at this asset path (folders never, whatever their name).</summary>
        public static bool IsKept(string path, ProjectKinds kept)
        {
            if (kept != ProjectKinds.None && (kept & KindOf(path)) == 0) return false;
            return !AssetDatabase.IsValidFolder(path);
        }

        /// <summary>Forgets everything read (a project change no import explains, tests).</summary>
        internal static void Forget()
        {
            kinds = null;
            made.Clear();
        }
    }

    /// <summary>
    /// The kept files a list does not show yet, for each folder line in it: a line holding some it does not show (folded,
    /// or the files deeper) gets chips that unfold the way to them. Made for each rebuild of the list from the lines it
    /// shows, then only looked up.
    /// </summary>
    internal sealed class MatchesShown
    {
        private readonly FolderMatches matches;
        private readonly HashSet<string> shown = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> shownBelow = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> shownOwn = new Dictionary<string, int>(StringComparer.Ordinal);

        public FolderMatches Matches => matches;

        /// <summary>The kept files among <paramref name="listed"/> (paths of the lines on screen, in both lists) are shown.</summary>
        public MatchesShown(FolderMatches matches, IEnumerable<string> listed)
        {
            this.matches = matches;
            foreach (string path in listed)
            {
                if (string.IsNullOrEmpty(path)) continue;
                string parent = FolderMatches.ParentOf(path);
                if (parent == null || !matches.Contains(path) || !shown.Add(path)) continue;
                shownOwn.TryGetValue(parent, out int n);
                shownOwn[parent] = n + 1;
                for (string p = parent; p != null; p = FolderMatches.ParentOf(p))
                {
                    shownBelow.TryGetValue(p, out int m);
                    shownBelow[p] = m + 1;
                }
            }
        }

        /// <summary>Whether the folder is dimmed: nothing it holds is kept.</summary>
        public bool Dim(string folder) => !matches.Holds(folder);

        /// <summary>
        /// How many kept files a folder line leads to that are not on screen: all it holds when folded; when open (its folders
        /// are lines of their own, which carry theirs), only its own files.
        /// </summary>
        public int Hidden(string folder, bool open)
        {
            if (open)
            {
                shownOwn.TryGetValue(folder, out int n);
                return matches.OwnCount(folder) - n;
            }
            shownBelow.TryGetValue(folder, out int m);
            return matches.Below(folder) - m;
        }

        /// <summary>The first <paramref name="max"/> of them, its own first, then folder by folder, by name.</summary>
        public List<string> HiddenFiles(string folder, bool open, int max)
        {
            var result = new List<string>();
            Collect(folder, !open, max, result);
            return result;
        }

        private void Collect(string folder, bool deep, int max, List<string> result)
        {
            foreach (string file in matches.Own(folder))
            {
                if (result.Count >= max) return;
                if (!shown.Contains(file)) result.Add(file);
            }
            if (!deep) return;
            foreach (string child in matches.Folders(folder))
            {
                if (result.Count >= max) return;
                shownBelow.TryGetValue(child, out int m);
                if (matches.Below(child) > m) Collect(child, true, max, result);
            }
        }
    }
}
