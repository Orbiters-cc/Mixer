using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>Copy, Cut and Paste in a text field of a Mixer window: the text's, as the editor delivers them.</summary>
    internal static class TextKeys
    {
        public static void Check(EditorWindow window, TextField field)
        {
            var input = field.Q(TextField.textInputUssName);
            input.Focus();
            field.SetValueWithoutNotify("some text");
            // The text on screen, which the selection is made in, follows the value at the next repaint.
            Repaint(window);
            field.SelectAll();
            EditorGUIUtility.systemCopyBuffer = "before";
            Send(window, KeyCode.C);
            Assert.That(EditorGUIUtility.systemCopyBuffer, Is.EqualTo("some text"), "Ctrl+C copies the text");
            EditorGUIUtility.systemCopyBuffer = "other";
            Repaint(window);
            field.SelectAll();
            Send(window, KeyCode.V);
            Assert.That(field.text, Is.EqualTo("other"), "Ctrl+V pastes text");
            Repaint(window);
            field.SelectAll();
            Send(window, KeyCode.X);
            Assert.That(field.text, Is.Empty, "Ctrl+X cuts the text");
            Assert.That(EditorGUIUtility.systemCopyBuffer, Is.EqualTo("other"));
        }

        private static void Repaint(EditorWindow window) =>
            typeof(EditorWindow).GetMethod("RepaintImmediately", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(window, null);

        // By the editor's own route: the window first, then the Shortcut Manager, which makes it the Edit menu's command.
        private static void Send(EditorWindow window, KeyCode key) =>
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = key, modifiers = EventModifiers.Control });
    }
}
