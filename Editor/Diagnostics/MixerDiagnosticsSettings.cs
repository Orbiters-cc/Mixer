using Orbiters.Toolkit.Editor;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// "Mixer · Diagnostics" card of the Orbiters settings window: the switch of <see cref="MixerIssueReporter"/> (on until
    /// turned off) and the lowest severity it sends on its own, with what sharing sends (the Toolkit reporter's consent text).
    /// </summary>
    internal static class MixerDiagnosticsSettings
    {
        /// <summary>Called by Mixer's own settings, so the card comes after them.</summary>
        internal static void Register() => OrbitersSettingsWindow.RegisterSection("Mixer · Diagnostics", Build);

        internal static VisualElement Build()
        {
            var reporter = MixerIssueReporter.Reporter;
            var box = new VisualElement();
            var row = new VisualElement();
            row.AddToClassList("orbiters-settings__feature");
            row.AddToClassList("orbiters-settings__feature--first");
            row.style.paddingTop = 0;
            box.Add(row);
            var texts = new VisualElement();
            texts.AddToClassList("orbiters-settings__feature-texts");
            row.Add(texts);
            var label = new Label("Share Mixer diagnostics");
            label.AddToClassList("orbiters-settings__feature-label");
            texts.Add(label);
            var description = new Label("Covers Mixer, the Mixer Hierarchy and Project, the Mixer console and Mixer Git. " + reporter.ConsentText);
            description.AddToClassList("orbiters-settings__feature-description");
            texts.Add(description);

            var level = new SegmentedControl(OrbitersIssueReporter.SendLevelNames, index => reporter.SendLevel = index)
            {
                tooltip = "The least severe entry sent: Warning, Error or Exception."
            };
            level.SetIndex(reporter.SendLevel);
            level.style.marginTop = 4;
            level.SetEnabled(reporter.ShareIssueLogs);

            var toggle = new ToggleSwitch(reporter.ShareIssueLogs, on =>
            {
                reporter.ShareIssueLogs = on;
                level.SetEnabled(on);
            });
            toggle.AddToClassList("orbiters-settings__feature-toggle");
            row.Add(toggle);

            var from = new Label("Send from");
            from.AddToClassList("orbiters-settings__caption");
            from.style.marginTop = 2;
            box.Add(from);
            box.Add(level);
            return box;
        }
    }
}
