using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using UnityEditor;
using UnityEditor.Build.Content;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// Copy, Cut and Paste of assets through the clipboard of Unity's own Project window
    /// (<c>UnityEditor.AssetClipboardUtility</c>, internal, by reflection): what one window copied or cut, the other pastes,
    /// with the same names and the same Undo of a move. The scene objects' counterpart is <see cref="UnityClipboard"/>.
    /// </summary>
    internal static class UnityAssetClipboard
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type UtilityType = typeof(EditorWindow).Assembly.GetType("UnityEditor.AssetClipboardUtility");
        private static readonly FieldInfo Action = UtilityType?.GetField("performedAction", Static);
        private static readonly FieldInfo Taken = UtilityType?.GetField("assetClipboard", Static);
        private static readonly MethodInfo TakeMethod = UtilityType?.GetMethod("CutCopyAssets", Static, null, new[] { typeof(IEnumerable<Object>) }, null);
        private static readonly MethodInfo PasteCopiedMethod = UtilityType?.GetMethod("PasteCopiedAssets", Static, null, new[] { typeof(string) }, null);
        private static readonly MethodInfo PasteCutMethod = UtilityType?.GetMethod("PasteCutAssets", Static, null, new[] { typeof(string) }, null);
        private static readonly MethodInfo CancelCutMethod = UtilityType?.GetMethod("CancelCut", Static, null, Type.EmptyTypes, null);

        /// <summary>Whether Unity's own routines were found (tests: they are, on every Unity the package supports).</summary>
        internal static bool Available => Action != null && Taken != null && TakeMethod != null && PasteCopiedMethod != null && PasteCutMethod != null && CancelCutMethod != null;

        /// <summary>Whether assets were cut and wait for a Paste.</summary>
        internal static bool HasCut => Available && Action.GetValue(null).ToString() == "Cut";

        /// <summary>What Copy or Cut took and still exists.</summary>
        internal static List<Object> Objects =>
            Available && Action.GetValue(null).ToString() != "None"
                ? ((IEnumerable)Taken.GetValue(null)).Cast<ObjectIdentifier>().Select(ObjectIdentifier.ToObject).Where(o => o != null).ToList()
                : new List<Object>();

        internal static void Take(IEnumerable<Object> assets, bool cut)
        {
            if (!Available) throw new NotSupportedException("Copying assets needs Unity's AssetClipboardUtility, which this Unity version lacks.");
            Invoke(TakeMethod, new object[] { assets });
            Action.SetValue(null, Enum.Parse(Action.FieldType, cut ? "Cut" : "Copy"));
        }

        /// <summary>Copies what was copied into a folder, or moves what was cut there; the assets' new paths.</summary>
        internal static List<string> PasteInto(string folder)
        {
            bool cut = HasCut;
            // Unity lists them as they are read: read once, here.
            var pasted = ((IEnumerable<Object>)Invoke(cut ? PasteCutMethod : PasteCopiedMethod, folder)).Where(o => o != null).Select(AssetDatabase.GetAssetPath).ToList();
            if (cut) Forget();
            return pasted;
        }

        internal static void Forget()
        {
            if (Available) Invoke(CancelCutMethod);
        }

        private static object Invoke(MethodInfo method, params object[] arguments)
        {
            try { return method.Invoke(null, arguments); }
            // Unity's own exception, not reflection's wrapper, so the console shows where it came from.
            catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
        }
    }
}
