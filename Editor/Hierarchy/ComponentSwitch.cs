using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// A component's enabled state switched from its icon on a Hierarchy row, as the Inspector's checkbox on its header
    /// switches it: the same components have one (Behaviours with a script that has something to switch, Renderers,
    /// Colliders, Cloth, LOD Groups...; <see cref="EditorUtility.GetObjectEnabled"/> tells), the same serialized property is
    /// written (so a prefab instance records an override), one Undo step per click, the scene marked changed.
    /// </summary>
    internal static class ComponentSwitch
    {
        /// <summary>Whether <paramref name="component"/> can be switched on and off (Transform and components without an
        /// enabled state cannot; neither can a missing script).</summary>
        internal static bool CanSwitch(Component component) =>
            component != null && !(component is Transform) && EditorUtility.GetObjectEnabled(component) >= 0;

        /// <summary>Whether <paramref name="component"/> is on (components that cannot be switched count as on).</summary>
        internal static bool IsOn(Component component) => component == null || EditorUtility.GetObjectEnabled(component) != 0;

        /// <summary>
        /// What a click on <paramref name="clicked"/>'s icon switches. Alone, unless its object is one of several selected
        /// objects: then, as the Inspector edits the component of a multi-selection, the component of the same type at the
        /// same place among that type's components on every selected object that has one (others are left alone).
        /// </summary>
        internal static List<Component> Targets(Component clicked, IList<GameObject> selection)
        {
            var targets = new List<Component>();
            if (!CanSwitch(clicked)) return targets;
            targets.Add(clicked);
            var go = clicked.gameObject;
            if (selection == null || selection.Count < 2 || !selection.Contains(go)) return targets;
            var type = clicked.GetType();
            int rank = Rank(clicked);
            foreach (var other in selection)
            {
                if (other == null || other == go) continue;
                var same = other.GetComponents(type).Where(c => c != null && c.GetType() == type).ElementAtOrDefault(rank);
                if (CanSwitch(same)) targets.Add(same);
            }
            return targets;
        }

        // The place of a component among those of its exact type on its object.
        private static int Rank(Component component)
        {
            var type = component.GetType();
            int rank = 0;
            foreach (var c in component.GetComponents(type))
            {
                if (c == component) return rank;
                if (c != null && c.GetType() == type) rank++;
            }
            return 0;
        }

        /// <summary>
        /// Switches what a click on <paramref name="clicked"/>'s icon switches (<see cref="Targets"/>) to the opposite of
        /// <paramref name="clicked"/>'s state, in one Undo step. Returns the components switched.
        /// </summary>
        internal static List<Component> Toggle(Component clicked, IList<GameObject> selection)
        {
            var targets = Targets(clicked, selection);
            if (targets.Count == 0) return targets;
            bool on = !IsOn(clicked);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            string name = (on ? "Enable " : "Disable ") + Title(clicked) + (targets.Count == 1 ? "" : " on " + targets.Count + " objects");
            foreach (var component in targets) Set(component, on, name);
            Undo.SetCurrentGroupName(name);
            Undo.CollapseUndoOperations(group);
            return targets;
        }

        private static void Set(Component component, bool on, string undoName)
        {
            // The property the Inspector's checkbox writes: recorded for Undo, as a prefab instance's override, and the
            // scene marked changed, by the serialized object.
            var serialized = new SerializedObject(component);
            var enabled = serialized.FindProperty("m_Enabled");
            if (enabled != null && enabled.propertyType == SerializedPropertyType.Boolean)
            {
                enabled.boolValue = on;
                serialized.ApplyModifiedProperties();
                return;
            }
            // A component whose state is not that property (none known): Unity's own switch, recorded the same way.
            Undo.RecordObject(component, undoName);
            EditorUtility.SetObjectEnabled(component, on);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorUtility.SetDirty(component);
        }

        /// <summary>
        /// The component's name as its Inspector header names it: a script's "Pipeline Manager (Script)", a built-in
        /// component's "Audio Listener" (Unity's header title for some, such as a Mesh Filter, starts with the object's name).
        /// </summary>
        internal static string Title(Component component) =>
            component == null ? "Missing script" : component is MonoBehaviour ? ObjectNames.GetInspectorTitle(component) : ObjectNames.NicifyVariableName(component.GetType().Name);
    }
}
