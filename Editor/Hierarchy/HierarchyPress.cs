using System.Collections.Generic;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// What a press on a Hierarchy row selects, and what a drag started from it carries, as Unity's own Hierarchy (its tree
    /// view) does: a press that may become a drag changes nothing yet; the selection changes when the button is released
    /// over the same row without a drag. So the Inspector keeps showing the object being edited while a row is dragged
    /// into one of its fields.
    /// </summary>
    internal static class HierarchyPress
    {
        /// <summary>
        /// The selection a click on <paramref name="clicked"/> makes (instance IDs). Shift with an anchor: the rows from
        /// the anchor to it (<paramref name="range"/>); Ctrl (Cmd): <paramref name="selected"/> with it added or removed;
        /// a plain click: it alone, or the whole selection when <paramref name="keepSelection"/> and it is part of it (a
        /// press, which may start a drag of everything selected).
        /// </summary>
        internal static List<int> Selection(int clicked, IReadOnlyList<int> selected, IReadOnlyList<int> range, bool shift, bool action, bool keepSelection)
        {
            var ids = new List<int>();
            if (shift && range != null)
            {
                ids.AddRange(range);
                return ids;
            }
            if (selected != null) ids.AddRange(selected);
            if (action)
            {
                if (!ids.Remove(clicked)) ids.Add(clicked);
                return ids;
            }
            if (keepSelection && ids.Contains(clicked)) return ids;
            ids.Clear();
            ids.Add(clicked);
            return ids;
        }

        /// <summary>
        /// What a drag from <paramref name="clicked"/> carries: the selection its press would make when that holds the row
        /// (dragging one of several selected rows drags them all), else the row alone (dragging an unselected row while
        /// others are selected drags that row only, and leaves the selection as it is).
        /// </summary>
        internal static List<int> Dragged(int clicked, IReadOnlyList<int> selected, IReadOnlyList<int> range, bool shift, bool action)
        {
            var ids = Selection(clicked, selected, range, shift, action, keepSelection: true);
            if (!ids.Contains(clicked)) { ids.Clear(); ids.Add(clicked); }
            return ids;
        }
    }
}
