using System.IO;
using System.Linq;
using NUnit.Framework;
using Orbiters.Toolkit.Editor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// Mixer's use of Orbiters Toolkit's shared issue reporter (masking, queueing, sending and the on-by-default setting are
    /// the Toolkit's, tested there): which logs are Mixer's, which are notes, and that no name leaves with them.
    /// </summary>
    public sealed class MixerIssueReportingTests
    {
        private static string Logged(string method) => "UnityEngine.Debug:LogWarning (object)\n" + method + " () (at Packages/sample.cs:12)\nUnityEditor.EditorApplication:Internal_CallUpdateFunctions ()";

        [Test]
        public void TheReporterIsMixers()
        {
            Assert.AreEqual("Mixer", MixerIssueReporter.Reporter.ToolName, "The name the website's Issues tab filters by.");
            Assert.AreEqual("orbiters.mixer", MixerIssueReporter.Options().PackageName, "Reports say its version.");
            StringAssert.Contains("Mixer's own warnings and errors", MixerIssueReporter.Reporter.ConsentText);
        }

        [Test]
        public void EveryPartOfMixerIsReportedAndNothingElse()
        {
            var reporter = MixerIssueReporter.Reporter;
            foreach (string own in new[]
                     {
                         "Orbiters.Mixer.Editor.MixerAutosave:Write", "Orbiters.Mixer.Editor.Capture.CaptureRun:Fail", "Orbiters.Mixer.Splats.SplatRenderer:Draw",
                         "Orbiters.UnitGit.Editor.UnitGitBackups:Create", "Orbiters.Logger.Editor.LogCapture:Read"
                     })
                Assert.True(reporter.IsOwnLog(Logged(own), LogType.Warning), own);
            foreach (string other in new[] { "SomeVendor.Tool:Run", "Orbiters.ReFit.ReFitEngine:Run", "Orbiters.MixerLike.Tool:Run" })
                Assert.False(reporter.IsOwnLog(Logged(other), LogType.Warning), other);
            foreach (string test in new[] { "Orbiters.Mixer.Editor.Tests.Sample:Case", "Orbiters.UnitGit.Editor.Tests.Sample:Case", "Orbiters.Logger.Editor.Tests.Sample:Case" })
                Assert.False(reporter.IsOwnLog(Logged(test), LogType.Warning), test);
            Assert.False(reporter.IsOwnLog(string.Empty, LogType.Error), "The console repeats the SDK's own upload errors without a stack trace: they are the SDK's.");
        }

        [Test]
        public void WhatThePersonDidIsNoFaultOfMixers()
        {
            var reporter = MixerIssueReporter.Reporter;
            string stack = Logged("Orbiters.Mixer.Editor.MixerAutosave:Read");
            Assert.False(reporter.IsOwnLog("[Mixer] 'Hoodie' changed since its edits were autosaved (reimported?): they were made on the mesh before, and are not applied.", stack, LogType.Warning));
            Assert.True(reporter.IsOwnLog("[Mixer] The autosave of 'Hoodie' could not be read (cut short): nothing of it was applied.", stack, LogType.Warning));
            // Each note is still one Mixer writes: a reworded message would be reported again.
            string root = Path.GetFullPath("Packages/orbiters.mixer");
            string source = string.Join("\n", new[] { "Editor", "Runtime" }.SelectMany(f => Directory.GetFiles(Path.Combine(root, f), "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.EndsWith("MixerIssueReporter.cs")).Select(File.ReadAllText));
            foreach (string outcome in MixerIssueReporter.Outcomes) StringAssert.Contains(outcome, source);
        }

        [Test]
        public void NoNameLeavesWithAMessage()
        {
            foreach (string message in new[]
                     {
                         "[Mixer] The autosave of 'Mira Hoodie' could not be written (Disk full): its edits are only in memory until the next autosave works.",
                         "[Mixer] 'Assets/Mira's Avatar/Body.asset' could not be updated in place (it keeps what it had): the commit of Mira Body (1) goes to a file of its own.",
                         "[Mixer] 'Mira' was showing a Mixer working mesh no session shows (a copy of an edited object): it shows 'Mira Body' now.",
                         "[Mixer] The mesh of Mira Body was not sent to Blender: the socket is closed",
                         "[Mixer Git] Creating VRChat avatar upload commit for Mira 2.0.",
                         "[Mixer Git] Created VRChat avatar upload commit 1a2b3c4 for Mira 2.0.",
                         "Mixer: Mira's room has 12,345,678 splats; Mixer draws at most 8,000,000.",
                         "[Mixer capture] 300 frames of Mira's room at 1920×1080, post none",
                         "[Mixer] The Hierarchy's kept rows differ from rows built from scratch:\n3: Mira\n4: Mira Body",
                         "fatal: 'feature/mira' is not a commit and a branch 'mira' cannot be created from it",
                     })
            {
                string sent = MixerIssueReporter.Clean(message);
                StringAssert.DoesNotContain("Mira", sent);
                StringAssert.DoesNotContain("mira", sent);
                StringAssert.Contains("[name]", sent);
            }
            const string code = "Could not load type 'Orbiters.Toolkit.Editor.Thing' (Couldn't find it, Mixer's copy doesn't have it)";
            Assert.AreEqual(code, MixerIssueReporter.Clean(code), "Code is not a name.");
            StringAssert.Contains("could not be written (Disk full)", MixerIssueReporter.Clean("[Mixer] The autosave of 'Mira' could not be written (Disk full): its"));
        }

        [Test]
        public void AFailedGitActionSaysWhyWithoutBranchesOrFiles()
        {
            string report = MixerIssueReporter.GitReport("checkout feature/mira",
                "hint: ignore this\nfatal: unable to write new index file for feature/mira and mira-old\n\tAssets/Mira/Body.fbx", new[] { "main", "mira-old" });
            Assert.AreEqual("Mixer Git: checkout failed: fatal: unable to write new index file for [name] and [name]", report);
            Assert.AreEqual("Mixer Git: push failed", MixerIssueReporter.GitReport("push", null, null));
        }

        [Test]
        public void TheSettingsCardAndTheNoticeAreThere()
        {
            var card = MixerDiagnosticsSettings.Build();
            Assert.NotNull(card.Q<ToggleSwitch>());
            Assert.NotNull(card.Q<SegmentedControl>());
            Assert.NotNull(MixerIssueReporter.Notice());
        }
    }
}
