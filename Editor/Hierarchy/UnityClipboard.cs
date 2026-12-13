using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// Copy, Cut, Paste, Paste as Child and Duplicate of scene objects through the routines Unity's own Hierarchy calls
    /// (<c>UnityEditor.ClipboardUtility</c>, internal, by reflection): the same pasteboard, the same cut (a cut in either
    /// Hierarchy is moved by a Paste in the other, and every reference to the moved objects holds), the same prefab rules,
    /// the same Undo steps and the same "Set as Default Parent". Unity versions without that class (none of the 2022.3
    /// line) fall back to Unity's public <see cref="Unsupported"/> pasteboard calls, where a cut is a copy and Paste as
    /// Child is not offered.
    /// </summary>
    internal static class UnityClipboard
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type UtilityType = typeof(EditorWindow).Assembly.GetType("UnityEditor.ClipboardUtility");
        private static readonly Type CutBoardType = typeof(EditorWindow).Assembly.GetType("UnityEditor.CutBoard");
        private static readonly MethodInfo CopyMethod = UtilityType?.GetMethod("CopyGO", Static, null, Type.EmptyTypes, null);
        private static readonly MethodInfo CutMethod = UtilityType?.GetMethod("CutGO", Static, null, Type.EmptyTypes, null);
        private static readonly MethodInfo PasteMethod = UtilityType?.GetMethod("PasteGO", Static, null, new[] { typeof(Transform) }, null);
        private static readonly MethodInfo PasteAsChildMethod = UtilityType?.GetMethod("PasteGOAsChild", Static, null, Type.EmptyTypes, null);
        private static readonly MethodInfo CanPasteAsChildMethod = UtilityType?.GetMethod("CanPasteAsChild", Static, null, Type.EmptyTypes, null);
        private static readonly MethodInfo DuplicateMethod = UtilityType?.GetMethod("DuplicateGO", Static, null, new[] { typeof(Transform) }, null);
        private static readonly MethodInfo ResetCutMethod = UtilityType?.GetMethod("ResetCutboardAndRepaintHierarchyWindows", Static, null, Type.EmptyTypes, null);
        private static readonly PropertyInfo HasCutProperty = CutBoardType?.GetProperty("hasCutboardData", Static);
        private static readonly Func<GameObject, bool> IsCutFunction = MakeIsCut();

        /// <summary>Whether Unity's own routines were found (tests: they are, on every Unity the package supports).</summary>
        internal static bool Available => CopyMethod != null && CutMethod != null && PasteMethod != null && PasteAsChildMethod != null
                                         && CanPasteAsChildMethod != null && DuplicateMethod != null && ResetCutMethod != null
                                         && HasCutProperty != null && IsCutFunction != null;

        private static Func<GameObject, bool> MakeIsCut()
        {
            var method = CutBoardType?.GetMethod("IsGameObjectPartOfCutAndPaste", Static, null, new[] { typeof(GameObject) }, null);
            if (method == null || method.ReturnType != typeof(bool)) return null;
            return (Func<GameObject, bool>)Delegate.CreateDelegate(typeof(Func<GameObject, bool>), method);
        }

        /// <summary>Copies the selected scene objects to Unity's pasteboard (and forgets a cut, as Unity does).</summary>
        internal static void Copy()
        {
            if (CopyMethod != null) Invoke(CopyMethod); else Unsupported.CopyGameObjectsToPasteboard();
        }

        /// <summary>Cuts the selected scene objects: they stay, shown as cut, until a Paste moves them.</summary>
        internal static void Cut()
        {
            if (CutMethod != null) Invoke(CutMethod); else Unsupported.CopyGameObjectsToPasteboard();
        }

        /// <summary>Pastes beside the selected object (moves what was cut; else copies Unity's pasteboard), or under the
        /// default parent, Prefab Mode's root or the active scene's root as Unity's Hierarchy does.</summary>
        internal static void Paste()
        {
            if (PasteMethod != null) Invoke(PasteMethod, FallbackParent()); else Unsupported.PasteGameObjectsFromPasteboard();
        }

        /// <summary>Whether Paste as Child has somewhere to go (one selected scene object) and something to paste.</summary>
        internal static bool CanPasteAsChild() => CanPasteAsChildMethod != null && (bool)Invoke(CanPasteAsChildMethod);

        /// <summary>Pastes under the selected object (as the last children).</summary>
        internal static void PasteAsChild()
        {
            if (PasteAsChildMethod == null) throw new NotSupportedException("Paste as Child needs Unity's ClipboardUtility, which this Unity version lacks.");
            Invoke(PasteAsChildMethod);
        }

        /// <summary>Duplicates the selected scene objects beside themselves.</summary>
        internal static void Duplicate()
        {
            if (DuplicateMethod != null) Invoke(DuplicateMethod, FallbackParent()); else Unsupported.DuplicateGameObjectsUsingPasteboard();
        }

        /// <summary>Whether something was cut and waits for a Paste.</summary>
        internal static bool HasCut => HasCutProperty != null && (bool)HasCutProperty.GetValue(null);

        /// <summary>Whether <paramref name="go"/> was cut (or is inside what was): its row shows dimmed.</summary>
        internal static bool IsCut(GameObject go) => go != null && IsCutFunction != null && HasCut && IsCutFunction(go);

        /// <summary>Forgets what was cut: nothing moves at the next Paste.</summary>
        internal static void ForgetCut()
        {
            if (ResetCutMethod != null && HasCut) Invoke(ResetCutMethod);
        }

        // Unity's Hierarchy gives its clipboard the parent new objects go under: Prefab Mode's root there, none in a scene
        // (where Unity's default parent, set from the Hierarchy's menu, is read by the routines themselves).
        private static Transform FallbackParent()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && stage.prefabContentsRoot != null ? stage.prefabContentsRoot.transform : null;
        }

        private static object Invoke(MethodInfo method, params object[] arguments)
        {
            try { return method.Invoke(null, arguments.Length == 0 ? null : arguments); }
            // Unity's own exception, not reflection's wrapper, so the console shows where it came from.
            catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
        }
    }
}
