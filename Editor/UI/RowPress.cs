using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// What a press on a row of the Hierarchy or the Project selects, and what a drag started from it carries, as Unity's
    /// own windows do: a press that may become a drag changes nothing yet; the selection changes when the button is
    /// released over the same row without a drag. So the Inspector keeps showing the object being edited while a row is
    /// dragged into one of its fields. Rows are instance IDs in the Hierarchy, paths in the Project.
    /// </summary>
    internal static class RowPress
    {
        /// <summary>How far the pointer moves with the button held before a press is a drag, in points.</summary>
        internal const float DragDistance = 5f;

        /// <summary>
        /// The selection a click on <paramref name="clicked"/> makes. Shift with an anchor: the rows from the anchor to it
        /// (<paramref name="range"/>); Ctrl (Cmd): <paramref name="selected"/> with it added or removed; a plain click: it
        /// alone, or the whole selection when <paramref name="keepSelection"/> and it is part of it (a press, which may
        /// start a drag of everything selected).
        /// </summary>
        internal static List<T> Selection<T>(T clicked, IEnumerable<T> selected, IEnumerable<T> range, bool shift, bool action, bool keepSelection)
        {
            var rows = new List<T>();
            if (shift && range != null)
            {
                rows.AddRange(range);
                return rows;
            }
            if (selected != null) rows.AddRange(selected);
            if (action)
            {
                if (!rows.Remove(clicked)) rows.Add(clicked);
                return rows;
            }
            if (keepSelection && rows.Contains(clicked)) return rows;
            rows.Clear();
            rows.Add(clicked);
            return rows;
        }

        /// <summary>
        /// What a drag from <paramref name="clicked"/> carries: the selection its press would make when that holds the row
        /// (dragging one of several selected rows drags them all), else the row alone (dragging an unselected row while
        /// others are selected drags that row only, and leaves the selection as it is).
        /// </summary>
        internal static List<T> Dragged<T>(T clicked, IEnumerable<T> selected, IEnumerable<T> range, bool shift, bool action)
        {
            var rows = Selection(clicked, selected, range, shift, action, keepSelection: true);
            if (!rows.Contains(clicked)) { rows.Clear(); rows.Add(clicked); }
            return rows;
        }

        /// <summary>
        /// Starts Unity's drag and drop of scene objects or assets (tests replace it: a drag only starts from a real mouse
        /// event). Assets and folders travel with their paths too; a sub-asset (a model's mesh) as its object only.
        /// </summary>
        internal static Action<Object[]> StartUnityDrag = objects =>
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = objects;
            DragAndDrop.paths = objects.Where(AssetDatabase.IsMainAsset).Select(AssetDatabase.GetAssetPath).ToArray();
            DragAndDrop.StartDrag(objects.Length == 1 ? objects[0].name : "<Multiple>");
        };

        /// <summary>
        /// A press on a row that shows one object (a side panel's line, a favourite): released over it, <paramref
        /// name="click"/>; moved with the button held, a drag of <paramref name="dragged"/>.
        /// </summary>
        internal static void ClickOrDrag(VisualElement row, PointerDownEvent press, Action click, Func<Object> dragged)
        {
            if (press.button != 0) return;
            var start = (Vector2)press.position;
            int pointer = press.pointerId;
            EventCallback<PointerMoveEvent> move = null;
            EventCallback<PointerUpEvent> up = null;
            EventCallback<PointerCaptureOutEvent> lost = null;
            void End()
            {
                row.UnregisterCallback(move);
                row.UnregisterCallback(up);
                row.UnregisterCallback(lost);
                row.RemoveFromClassList(MixerUi.PressedClass);
                row.ReleasePointer(pointer);
            }
            move = evt =>
            {
                // A release outside the window never came back as a pointer up: a move without the button held is no drag.
                if ((evt.pressedButtons & 1) == 0) { End(); return; }
                if (((Vector2)evt.position - start).magnitude < DragDistance) return;
                End();
                var item = dragged();
                if (item != null) StartUnityDrag(new[] { item });
            };
            up = evt =>
            {
                End();
                if (row.worldBound.Contains(evt.position)) click();
            };
            lost = _ => End();
            row.RegisterCallback(move);
            row.RegisterCallback(up);
            row.RegisterCallback(lost);
            row.AddToClassList(MixerUi.PressedClass);
            row.CapturePointer(pointer);
            press.StopPropagation();
        }
    }
}
