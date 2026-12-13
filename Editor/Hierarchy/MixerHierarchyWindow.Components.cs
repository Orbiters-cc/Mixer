using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor
{
    // The component icons at the end of a row: hovering one tells the component's name and what a click does, a click
    // switches the component on or off (ComponentSwitch), and a switched-off one carries a small red cross. Past four icons,
    // "+N" lists the others in a menu that switches them too.
    internal sealed partial class MixerHierarchyWindow
    {
        [NonSerialized] private HierarchyPopover popover;

        /// <summary>The popover shown over the rows (tests).</summary>
        internal HierarchyPopover Popover => popover;

        // Made once per pooled row: the icons answer for whatever component the row shows on them at the moment.
        private void HookComponentIcons(VisualElement row, RowView view)
        {
            for (int i = 0; i < RowView.ComponentIcons; i++)
            {
                int slot = i;
                var image = view.ComponentIcon[i];
                image.RegisterCallback<PointerDownEvent>(evt =>
                {
                    // The press is the icon's: no selection, no drag, no rename, no double-click framing.
                    evt.StopPropagation();
                    if (evt.button != 0) return;
                    var component = view.ComponentOf[slot];
                    if (!ComponentSwitch.CanSwitch(component)) return;
                    SwitchComponent(component);
                    ShowComponentPopover(image, view.ComponentOf[slot]);
                });
                image.RegisterCallback<PointerEnterEvent>(_ => ShowComponentPopover(image, view.ComponentOf[slot], delayed: true));
                image.RegisterCallback<PointerLeaveEvent>(_ => popover?.Hide(image));
            }
            var more = view.More;
            more.RegisterCallback<PointerDownEvent>(evt =>
            {
                evt.StopPropagation();
                if (evt.button != 0) return;
                popover?.Hide(more);
                ShowHiddenComponents(view, more);
            });
            more.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (view.Hidden.Count == 0) return;
                string names = string.Join(", ", view.Hidden.Select(ComponentSwitch.Title));
                popover?.Show(more, view.Hidden.Count + " more: " + names, "Click for the list", delayed: true);
            });
            more.RegisterCallback<PointerLeaveEvent>(_ => popover?.Hide(more));
        }

        // The icons of a row's components (Transform left out), the cross on those switched off, and "+N" for the rest.
        private void BindComponents(RowView view, HierarchyRow row)
        {
            int shown = 0;
            view.Hidden.Clear();
            if (ShowComponents && row.Object != null && !row.VrchatAvatar)
            {
                foreach (var component in row.Components)
                {
                    if (component == null || component is Transform) continue;
                    if (shown >= RowView.ComponentIcons) { view.Hidden.Add(component); continue; }
                    var image = view.ComponentIcon[shown];
                    image.image = AssetPreview.GetMiniThumbnail(component);
                    // The popover tells the name: Unity's tooltip would show beside it.
                    image.tooltip = null;
                    view.ComponentOf[shown] = component;
                    ShowState(view, shown);
                    MixerUi.Show(image, true);
                    shown++;
                }
            }
            for (int i = shown; i < RowView.ComponentIcons; i++)
            {
                MixerUi.Show(view.ComponentIcon[i], false);
                view.ComponentIcon[i].image = null;
                view.ComponentOf[i] = null;
            }
            bool more = view.Hidden.Count > 0;
            view.More.text = more ? "+" + view.Hidden.Count : "+";
            MixerUi.Show(view.More, more);
            view.ComponentsShown = shown + (more ? 1 : 0);
        }

        // One icon's look for its component's state: the cross when off, the hand cursor when it can be switched.
        // The icon's look for its component's state, and the popover's text when it is open on that icon (the rows are
        // bound again after an undo or a change elsewhere: the popover follows them).
        private void ShowState(RowView view, int slot)
        {
            var component = view.ComponentOf[slot];
            int state = component != null ? EditorUtility.GetObjectEnabled(component) : -1;
            view.ComponentState[slot] = state;
            var image = view.ComponentIcon[slot];
            image.EnableInClassList("mxh-row__component--switch", state >= 0 && !(component is Transform));
            image.EnableInClassList("mxh-row__component--off", state == 0);
            MixerUi.Show(view.OffMark[slot], state == 0);
            if (component != null) popover?.Refresh(image, ComponentText(component));
        }

        // Each tick, the icons on screen against their components' states: a switch made elsewhere (the Inspector, Undo, a
        // script in Play mode) shows without the rows being listed again. A few native reads per row on screen.
        private void PollComponentStates()
        {
            if (list == null || !ShowComponents) return;
            foreach (var element in list.Rows)
            {
                if (!(element.userData is RowView view) || view.ComponentsShown == 0) continue;
                if (element.resolvedStyle.display == DisplayStyle.None) continue;
                for (int i = 0; i < RowView.ComponentIcons; i++)
                {
                    var component = view.ComponentOf[i];
                    if (ReferenceEquals(component, null)) continue;
                    // A component removed: the structure change lists the rows again.
                    if (component == null) continue;
                    if (EditorUtility.GetObjectEnabled(component) == view.ComponentState[i]) continue;
                    ShowState(view, i);
                }
            }
        }

        // The click on an icon: the component, or the same one on every selected object when its row is part of a
        // selection of several (ComponentSwitch.Targets).
        private void SwitchComponent(Component component)
        {
            var switched = ComponentSwitch.Toggle(component, Selection.gameObjects);
            if (switched.Count == 0) return;
            // The icons of every row switched show their new state at once; the rows are listed again with the change events.
            PollComponentStates();
            MarkEdited();
        }

        private void ShowComponentPopover(VisualElement icon, Component component, bool delayed = false)
        {
            if (popover == null || component == null) return;
            var (title, hint) = ComponentText(component);
            popover.Show(icon, title, hint, delayed);
        }

        /// <summary>
        /// What the popover over a component's icon says: its name, and for one that can be switched, what a click does
        /// ("Click to disable" / "Click to enable", and on how many selected objects when the click reaches several).
        /// </summary>
        internal static (string title, string hint) ComponentText(Component component)
        {
            string title = ComponentSwitch.Title(component);
            if (!ComponentSwitch.CanSwitch(component)) return (title, null);
            bool on = ComponentSwitch.IsOn(component);
            int count = ComponentSwitch.Targets(component, Selection.gameObjects).Count;
            string hint = (on ? "Click to disable" : "Click to enable") + (count > 1 ? " on the " + count + " selected objects" : "");
            return (title, hint);
        }

        // "+N": the components past the icons, each switchable from the menu (a check: on), the others listed greyed.
        private void ShowHiddenComponents(RowView view, VisualElement anchor)
        {
            var menu = new GenericMenu();
            foreach (var component in view.Hidden.ToList())
            {
                if (component == null) continue;
                string title = ComponentSwitch.Title(component);
                var label = new GUIContent(title);
                if (ComponentSwitch.CanSwitch(component))
                {
                    var target = component;
                    menu.AddItem(label, ComponentSwitch.IsOn(component), () => { SwitchComponent(target); RefreshRows(); });
                }
                else menu.AddDisabledItem(label, false);
            }
            menu.DropDown(anchor.worldBound);
        }
    }

    /// <summary>
    /// The small red cross with a dark outline at the bottom right of a switched-off component's icon. Drawn as vector
    /// strokes, so it stays sharp at every display scale.
    /// </summary>
    internal sealed class ComponentOffMark : VisualElement
    {
        internal static readonly Color Fill = new Color(1f, 0.36f, 0.36f, 1f);
        internal static readonly Color Outline = new Color(0.04f, 0.04f, 0.04f, 0.95f);

        public ComponentOffMark()
        {
            AddToClassList("mxh-row__off");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        private void Draw(MeshGenerationContext context)
        {
            var r = contentRect;
            if (float.IsNaN(r.width) || r.width <= 0f) return;
            float size = Mathf.Min(r.width, r.height);
            // Long arms and thin strokes: an X at 100% too, not a dot. The round caps of the outline end at the box's edge.
            float outline = size * 0.42f, fill = size * 0.17f;
            float inset = outline * 0.5f + 0.1f;
            var a = new Vector2(r.x + inset, r.y + inset);
            var b = new Vector2(r.x + size - inset, r.y + size - inset);
            var c = new Vector2(r.x + size - inset, r.y + inset);
            var d = new Vector2(r.x + inset, r.y + size - inset);
            var painter = context.painter2D;
            painter.lineCap = LineCap.Round;
            painter.lineJoin = LineJoin.Round;
            Cross(painter, a, b, c, d, Outline, outline);
            Cross(painter, a, b, c, d, Fill, fill);
        }

        private static void Cross(Painter2D painter, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color, float width)
        {
            painter.strokeColor = color;
            painter.lineWidth = width;
            painter.BeginPath();
            painter.MoveTo(a);
            painter.LineTo(b);
            painter.MoveTo(c);
            painter.LineTo(d);
            painter.Stroke();
        }
    }

    /// <summary>
    /// A small card over the rows telling what a part of a row is and what a click on it does: a bold first line and a
    /// quieter second one. Shown under its anchor (above it at the window's bottom), kept inside the window, after a short
    /// hover; it never takes the pointer.
    /// </summary>
    internal sealed class HierarchyPopover : VisualElement
    {
        private const long DelayMs = 250;
        private readonly Label title, hint;
        private VisualElement anchor;
        private IVisualElementScheduledItem pending;

        public HierarchyPopover()
        {
            AddToClassList("mxh-popover");
            pickingMode = PickingMode.Ignore;
            title = MixerUi.Text("", "mxh-popover__title");
            hint = MixerUi.Text("", "mxh-popover__hint");
            Add(title);
            Add(hint);
            MixerUi.Show(this, false);
        }

        /// <summary>The element it is shown for (null: hidden or waiting).</summary>
        internal VisualElement Anchor => resolvedStyle.display == DisplayStyle.None ? null : anchor;
        internal string Title => title.text;
        internal string Hint => hint.text;

        public void Show(VisualElement target, string text, string secondLine, bool delayed)
        {
            pending?.Pause();
            pending = null;
            anchor = target;
            title.text = text;
            hint.text = secondLine ?? string.Empty;
            MixerUi.Show(hint, !string.IsNullOrEmpty(secondLine));
            if (delayed && resolvedStyle.display == DisplayStyle.None) pending = schedule.Execute(Place).StartingIn(DelayMs);
            else Place();
        }

        /// <summary>The texts again when its anchor's state changed while it shows (a switch made elsewhere).</summary>
        public void Refresh(VisualElement target, (string title, string hint) text)
        {
            if (target != anchor) return;
            title.text = text.title;
            hint.text = text.hint ?? string.Empty;
            MixerUi.Show(hint, !string.IsNullOrEmpty(text.hint));
        }

        public void Hide(VisualElement target)
        {
            if (target != null && target != anchor) return;
            pending?.Pause();
            pending = null;
            anchor = null;
            MixerUi.Show(this, false);
        }

        private void Place()
        {
            pending = null;
            if (anchor == null || anchor.panel == null || parent == null) { MixerUi.Show(this, false); return; }
            MixerUi.Show(this, true);
            // Placed once its size is known (the first layout after it shows), and again whenever it changes.
            UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            RegisterCallback<GeometryChangedEvent>(OnGeometry);
            Position();
        }

        private void OnGeometry(GeometryChangedEvent _) => Position();

        private void Position()
        {
            if (anchor == null || parent == null) return;
            var box = parent.WorldToLocal(anchor.worldBound);
            var room = parent.contentRect;
            float width = float.IsNaN(layout.width) ? 0f : layout.width, height = float.IsNaN(layout.height) ? 0f : layout.height;
            float x = Mathf.Clamp(box.center.x - width / 2f, 4f, Mathf.Max(4f, room.width - width - 4f));
            float y = box.yMax + 6f;
            if (y + height > room.height - 4f) y = box.yMin - height - 6f;
            style.left = Mathf.Round(x);
            style.top = Mathf.Round(Mathf.Max(4f, y));
        }
    }
}
