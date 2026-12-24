using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Orbiters.Toolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// Mixer's diagnostics, sent until the person turns them off, as every Orbiters tool's are: the warnings and errors of
    /// Mixer, its Hierarchy and Project, the Mixer console and Mixer Git, the failures their windows show
    /// (<see cref="Failed"/>, <see cref="GitFailed"/>) and a note when a commit, join, capture or bake ends
    /// (<see cref="Done"/>), through Orbiters Toolkit's shared reporter, which masks them and bounds what is sent. The
    /// console stays free of the Toolkit: its logs are recognised by their stack traces. Nothing leaves before the
    /// Toolkit's notice (<see cref="Notice"/>, in the Mixer window and the Mixer Hierarchy) was seen once on this computer.
    /// Its switch is <see cref="MixerDiagnosticsSettings"/>.
    /// <para>Mixer's messages name objects, assets and branches, for the person reading the Console: <see cref="Clean"/>
    /// takes them out of what is kept and sent. A new message puts a name between quotes, or gets its rule there.</para>
    /// </summary>
    [InitializeOnLoad]
    internal static class MixerIssueReporter
    {
        internal const string ToolName = "Mixer";

        // What Mixer tells the person about their project or their own action, not a fault of Mixer's: kept in the trail.
        internal static readonly string[] Outcomes =
        {
            "Play mode waits until Git has checked out the files",
            "changed since its edits were autosaved",
            "was being saved with Mixer's working copy of",
            "while Mixer edits it: the prefab keeps",
            "was being edited on is gone",
            "moving the bones it shares will pose it",
            "splats; Mixer draws at most",
            "Stopped by a script reload",
        };

        // Git refusing for a reason only the person can settle (their network, account, remote or changes).
        private static readonly Regex GitExpected = new Regex(
            @"fetch first|non-fast-forward|not possible to fast-forward|could not resolve host|failed to connect|connection (?:was reset|timed out)|authentication failed|" +
            @"could not read (?:username|password)|permission (?:to .+ )?denied|repository not found|nothing to commit|would be overwritten|local changes|conflict|" +
            @"no configured push destination|no upstream|no tracking information|already exists|please tell me who you are",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
        // 'Hoodie', 'Assets/Bob's Avatar/Body.fbx': to the first quote no word goes on after.
        private static readonly Regex Quoted = Rx(@"(?<!\w)'(.{1,260}?)'(?!\w)");
        // Types and namespaces in .NET's and Unity's messages are code, not names.
        private static readonly Regex CodeName = Rx(@"^(?:System|Unity\w*|Orbiters|Newtonsoft|Microsoft|VRC)(?:\.[\w`+\[\],]+)+$");
        // The names Mixer's messages give without quotes: what stands between the two groups.
        private static readonly Regex[] Unquoted =
        {
            Rx(@"(the commit of ).+?( goes to a file)"),
            Rx(@"(The mesh of ).+?( was not sent to Blender)"),
            Rx(@"(VRChat avatar upload commit (?:\w+ )?for ).+(\.$)"),
            Rx(@"(^Mixer: ).+( has [\d\s.,’']+ splats; Mixer draws)"),
            Rx(@"( frames of ).+( at \d+×\d+)"),
            Rx(@"(rows built from scratch:)[\s\S]+()"),
        };

        private static Regex Rx(string pattern) => new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));

        internal static IssueReporterOptions Options() => new IssueReporterOptions
        {
            ToolName = ToolName,
            SettingsKey = "Mixer",
            PackageName = "orbiters.mixer",
            // Mixer Git and the Mixer console keep the namespaces they had as packages of their own.
            Namespaces = new[] { "Orbiters.Mixer.", "Orbiters.UnitGit.", "Orbiters.Logger." },
            TestNamespaces = new[]
            {
                "Orbiters.Mixer.Editor.Tests", "Orbiters.Mixer.Editor.Capture.Tests", "Orbiters.Mixer.Editor.Performance.Tests",
                "Orbiters.Mixer.Editor.Splats.Tests", "Orbiters.UnitGit.Editor.Tests", "Orbiters.Logger.Editor.Tests"
            },
            IsOutcome = IsOutcome,
            Clean = Clean
        };

        // Registered as the editor loads, so what Mixer logs while it starts is not missed.
        internal static readonly OrbitersIssueReporter Reporter = OrbitersIssueReporter.Register(Options());

        static MixerIssueReporter()
        {
        }

        internal static bool IsOutcome(string message, LogType type) =>
            type != LogType.Exception && Outcomes.Any(o => message.IndexOf(o, StringComparison.Ordinal) >= 0);

        /// <summary>A message of Mixer's without the names of objects, assets, avatars, scenes and branches in it.</summary>
        internal static string Clean(string message)
        {
            foreach (var rule in Unquoted) message = rule.Replace(message, "$1[name]$2");
            return Quoted.Replace(message, m => CodeName.IsMatch(m.Groups[1].Value) ? m.Value : "[name]");
        }

        /// <summary>The card that says Mixer's diagnostics are sent; it hides itself once answered in any window.</summary>
        internal static DiagnosticsNotice Notice() => new DiagnosticsNotice(Reporter, "in Orbiters settings, under Mixer · Diagnostics");

        /// <summary>A failure a window shows without logging it: <paramref name="what"/> says what failed, without any name.</summary>
        internal static void Failed(string what, Exception exception = null) => Reporter.Shown(what, LogType.Warning, exception);

        /// <summary>Something the person asked for ended: what, with counts and durations, never a name.</summary>
        internal static void Done(string text) => Reporter.Event(text);

        /// <summary>
        /// A Git action Mixer Git shows as failed. Only the action's first word and Git's own fatal and error lines are kept,
        /// without the branches, files and commits in them; a refusal the person settles only joins the trail.
        /// </summary>
        internal static void GitFailed(string action, string message, IEnumerable<string> names)
        {
            if (!Reporter.ShareIssueLogs) return;
            string text = GitReport(action, message, names);
            if (GitExpected.IsMatch(message ?? string.Empty)) Reporter.Note(text, LogType.Warning);
            else Reporter.Shown(text);
        }

        internal static string GitReport(string action, string message, IEnumerable<string> names)
        {
            string label = (action ?? string.Empty).Trim();
            int space = label.IndexOf(' ');
            string verb = space < 0 ? label : label.Substring(0, space);
            // What follows the action's first word names a branch, a file or a shelf.
            var hidden = new List<string>(names ?? Array.Empty<string>());
            if (space > 0) hidden.AddRange(label.Substring(space + 1).Split(' ').Where(w => w.IndexOfAny(new[] { '/', '-', '_', '.' }) >= 0));
            var lines = (message ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var said = lines.Where(l => l.StartsWith("fatal:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("error:", StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (said.Count == 0) said = lines.Take(1).ToList();
            string what = OrbitersIssueReporter.WithoutNames(Clean(string.Join(" ", said)), hidden);
            return "Mixer Git: " + verb.ToLowerInvariant() + " failed" + (what.Length > 0 ? ": " + what : string.Empty);
        }
    }
}
