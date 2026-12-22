using UnityEditor;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// The keys and the Edit menu's commands of a window that answers as Unity's own does (the Hierarchy, the Project).
    /// UIToolkit sends both to the focused element. With none (what had the focus was hidden or removed, or the window was
    /// focused from its tab) it sends keys to the panel's root, above the window's root element, and the commands to
    /// nothing at all: Copy, Cut and Paste were lost. So both are heard at the panel's root, the window's root element
    /// takes the focus whenever nothing has it (<see cref="Hold"/>), and the windows answer Ctrl+C, Ctrl+X and Ctrl+V as
    /// keys too. A focused window hears a key first; Unity's Shortcut Manager makes a command only of one it leaves.
    /// </summary>
    internal sealed class WindowKeys
    {
        private readonly EditorWindow window;
        private readonly VisualElement root;
        private readonly EventCallback<KeyDownEvent> key;
        private readonly EventCallback<ValidateCommandEvent> validate;
        private readonly EventCallback<ExecuteCommandEvent> command;
        // The panel's root they are heard at (null: none).
        private VisualElement heard;

        internal WindowKeys(EditorWindow window, EventCallback<KeyDownEvent> key, EventCallback<ValidateCommandEvent> validate, EventCallback<ExecuteCommandEvent> command)
        {
            this.window = window;
            root = window.rootVisualElement;
            this.key = key;
            this.validate = validate;
            this.command = command;
            Hear(root.panel);
            root.RegisterCallback<AttachToPanelEvent>(evt => Hear(evt.destinationPanel));
            root.RegisterCallback<DetachFromPanelEvent>(_ => Hear(null));
        }

        internal void Stop() => Hear(null);

        private void Hear(IPanel panel)
        {
            var tree = panel?.visualTree;
            if (tree == heard) return;
            if (heard != null)
            {
                heard.UnregisterCallback(key, TrickleDown.TrickleDown);
                heard.UnregisterCallback(validate, TrickleDown.TrickleDown);
                heard.UnregisterCallback(command, TrickleDown.TrickleDown);
            }
            heard = tree;
            if (heard == null) return;
            heard.RegisterCallback(key, TrickleDown.TrickleDown);
            heard.RegisterCallback(validate, TrickleDown.TrickleDown);
            heard.RegisterCallback(command, TrickleDown.TrickleDown);
        }

        /// <summary>Gives the window's root element the focus when the window has it and nothing inside does (a command
        /// chosen in the Edit menu, or bound to another key, comes as a command only).</summary>
        internal void Hold()
        {
            if (root.panel == null || EditorWindow.focusedWindow != window) return;
            if (root.panel.focusController.focusedElement == null) root.Focus();
        }

        /// <summary>Whether an event is for a text field (a search, a rename), which keeps its own keys and commands: Ctrl+C
        /// copies text there.</summary>
        internal static bool InTextField(EventBase evt) =>
            evt.target is TextField || (evt.target as VisualElement)?.GetFirstAncestorOfType<TextField>() != null;
    }
}
