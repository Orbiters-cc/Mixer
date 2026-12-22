using System;
using System.Globalization;
using Orbiters.Toolkit.Editor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor
{
    /// <summary>Mixer's small UI vocabulary over UI Toolkit: presses that answer at once, pills, icons, cards, toasts.</summary>
    internal static class MixerUi
    {
        internal const string PressedClass = "mx-pressed";
        private const string PressableClass = "mx-pressable";
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        /// <summary>Shows the press at once and runs <paramref name="action"/> on press; a click still works (keyboard, assistive input).</summary>
        internal static void Press(VisualElement element, Action action)
        {
            bool handledByPress = false;
            long lastPress = 0;
            element.AddToClassList(PressableClass);
            element.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || !element.enabledInHierarchy || OnInnerButton(element, evt.target as VisualElement)) return;
                element.AddToClassList(PressedClass);
                long now = DateTime.UtcNow.Ticks;
                if (now - lastPress < TimeSpan.TicksPerMillisecond * 25) return;
                lastPress = now;
                handledByPress = true;
                element.schedule.Execute(() => handledByPress = false).StartingIn(800);
                evt.StopImmediatePropagation();
                evt.PreventDefault();
                action?.Invoke();
            }, TrickleDown.TrickleDown);
            element.RegisterCallback<PointerUpEvent>(_ => element.RemoveFromClassList(PressedClass));
            element.RegisterCallback<PointerLeaveEvent>(_ => element.RemoveFromClassList(PressedClass));
            element.RegisterCallback<PointerCaptureOutEvent>(_ => element.RemoveFromClassList(PressedClass));
            if (element is Button button)
            {
                button.clicked += () =>
                {
                    if (handledByPress) { handledByPress = false; return; }
                    action?.Invoke();
                };
            }
            element.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (element is Button) return;
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter || evt.keyCode == KeyCode.Space) { action?.Invoke(); evt.StopPropagation(); }
            });
        }

        /// <summary>
        /// For actions that lose something or open a dialog (Revert, Unload, Save as): the press shows at once, the action
        /// runs on the click (released over the same element), so a double click, or a button that slides under the
        /// pointer when another hides itself, never fires it by accident. Keyboard activation still works.
        /// </summary>
        internal static void Click(VisualElement element, Action action)
        {
            element.AddToClassList(PressableClass);
            element.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button == 0 && element.enabledInHierarchy && !OnInnerButton(element, evt.target as VisualElement)) element.AddToClassList(PressedClass);
            }, TrickleDown.TrickleDown);
            element.RegisterCallback<PointerUpEvent>(_ => element.RemoveFromClassList(PressedClass));
            element.RegisterCallback<PointerLeaveEvent>(_ => element.RemoveFromClassList(PressedClass));
            element.RegisterCallback<PointerCaptureOutEvent>(_ => element.RemoveFromClassList(PressedClass));
            if (element is Button button)
            {
                button.clicked += () => action?.Invoke();
                return;
            }
            element.RegisterCallback<ClickEvent>(evt => { if (evt.button == 0 && !OnInnerButton(element, evt.target as VisualElement)) action?.Invoke(); });
            element.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter || evt.keyCode == KeyCode.Space) { action?.Invoke(); evt.StopPropagation(); }
            });
        }

        private static bool OnInnerButton(VisualElement element, VisualElement target)
        {
            for (var current = target; current != null && current != element; current = current.parent)
                if (current is Button || current.ClassListContains(PressableClass)) return true;
            return false;
        }

        internal static Button Icon(IconGlyph glyph, string tooltip, Action action, string extraClass = null) => Icon(glyph, tooltip, action, null, extraClass);

        /// <summary>
        /// An icon button. <paramref name="onPointerDown"/> sees the press with its modifiers before the press handling
        /// (which stops the event for later handlers): for buttons whose action depends on Alt or Shift.
        /// </summary>
        internal static Button Icon(IconGlyph glyph, string tooltip, Action action, Action<PointerDownEvent> onPointerDown, string extraClass = null)
        {
            var button = new Button { tooltip = tooltip, text = string.Empty };
            button.AddToClassList("mx-icon-button");
            if (extraClass != null) button.AddToClassList(extraClass);
            var icon = new VectorIcon(glyph) { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("mx-icon");
            button.Add(icon);
            if (onPointerDown != null) button.RegisterCallback<PointerDownEvent>(evt => { if (evt.button == 0) onPointerDown(evt); }, TrickleDown.TrickleDown);
            Press(button, action);
            return button;
        }

        /// <summary>
        /// A rounded button; variants: primary, ghost, danger, accent. A <paramref name="destructive"/> one runs on the
        /// click instead of the press (<see cref="Click"/>).
        /// </summary>
        internal static Button Pill(string text, Action action, string variant = null, IconGlyph? glyph = null, string tooltip = null, bool destructive = false)
        {
            var button = new Button { text = string.Empty, tooltip = tooltip };
            button.AddToClassList("mx-button");
            if (!string.IsNullOrEmpty(variant)) button.AddToClassList("mx-button--" + variant);
            if (glyph.HasValue)
            {
                var icon = new VectorIcon(glyph.Value) { pickingMode = PickingMode.Ignore };
                icon.AddToClassList("mx-icon");
                button.Add(icon);
                button.AddToClassList("mx-button--with-icon");
            }
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("mx-button__label");
            button.Add(label);
            if (destructive) Click(button, action); else Press(button, action);
            return button;
        }

        internal static void SetPillText(Button pill, string text)
        {
            var label = pill.Q<Label>(className: "mx-button__label");
            if (label != null) label.text = text;
        }

        internal static Label Text(string text, string className)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            if (!string.IsNullOrEmpty(className)) foreach (var c in className.Split(' ')) label.AddToClassList(c);
            return label;
        }

        internal static VisualElement Box(string className, PickingMode picking = PickingMode.Position)
        {
            var box = new VisualElement { pickingMode = picking };
            if (!string.IsNullOrEmpty(className)) foreach (var c in className.Split(' ')) box.AddToClassList(c);
            return box;
        }

        internal static VisualElement Row(string className = null)
        {
            var row = Box(className);
            row.AddToClassList("mx-row");
            return row;
        }

        internal static VisualElement Spacer()
        {
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.AddToClassList("mx-spacer");
            spacer.style.flexGrow = 1;
            return spacer;
        }

        /// <summary>
        /// A small chip at the right of a row that jumps somewhere (the armature's bone buttons in the Hierarchy, the folders
        /// holding what the Project's filter keeps): pressed at once, as <see cref="Press"/>.
        /// </summary>
        internal static Button MiniChip(string text, string tooltip, Action action, string extraClass = null)
        {
            var chip = new Button { text = text, tooltip = tooltip };
            chip.AddToClassList("mx-minichip");
            if (!string.IsNullOrEmpty(extraClass)) foreach (var c in extraClass.Split(' ')) chip.AddToClassList(c);
            Press(chip, action);
            // The row under it takes no press (no selection, no drag start).
            chip.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation(), TrickleDown.TrickleDown);
            return chip;
        }

        /// <summary>A card with a small uppercase title.</summary>
        internal static VisualElement Card(string title, out VisualElement body, string extraClass = null)
        {
            var card = Box("mx-card");
            if (extraClass != null) card.AddToClassList(extraClass);
            if (!string.IsNullOrEmpty(title)) card.Add(Text(title, "mx-card__title"));
            body = Box("mx-card__body");
            card.Add(body);
            return card;
        }

        /// <summary>A setting row: title and detail on the left, a control on the right.</summary>
        internal static VisualElement Setting(string title, string detail, VisualElement control, bool first = false)
        {
            var row = Box("mx-setting");
            if (first) row.AddToClassList("mx-setting--first");
            var texts = Box("mx-setting__texts");
            texts.Add(Text(title, "mx-setting__title"));
            if (!string.IsNullOrEmpty(detail)) texts.Add(Text(detail, "mx-setting__detail"));
            row.Add(texts);
            if (control != null) { control.AddToClassList("mx-setting__control"); row.Add(control); }
            return row;
        }

        /// <summary>A chip (small rounded label), optionally removable.</summary>
        internal static VisualElement Chip(string text, Action onRemove = null, bool accent = false, string tooltip = null)
        {
            var chip = Box("mx-chip");
            if (accent) chip.AddToClassList("mx-chip--accent");
            chip.tooltip = tooltip;
            chip.Add(Text(text, "mx-chip__text"));
            if (onRemove != null) chip.Add(Icon(IconGlyph.Close, "Remove", onRemove, "mx-chip__remove"));
            return chip;
        }

        /// <summary>Class-driven entrance: added with <paramref name="from"/>, which is removed a frame later so transitions run.</summary>
        internal static void Enter(VisualElement element, string from, long delay = 16)
        {
            element.AddToClassList(from);
            element.schedule.Execute(() => element.RemoveFromClassList(from)).StartingIn(delay);
        }

        internal static void Show(VisualElement element, bool visible) => element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        internal static string Count(long value) => value.ToString("N0", Culture);

        internal static string Metres(float metres) =>
            metres >= 1f ? metres.ToString("0.00", Culture) + " m" : metres >= 0.01f ? (metres * 100f).ToString("0.0", Culture) + " cm" : (metres * 1000f).ToString("0.0", Culture) + " mm";

        internal static string Percent(float fraction) => Mathf.RoundToInt(fraction * 100f) + " %";

        internal static string Bytes(long bytes) =>
            bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", Culture) + " GB" :
            bytes >= 1L << 20 ? (bytes / (double)(1L << 20)).ToString("0.0", Culture) + " MB" :
            bytes >= 1L << 10 ? (bytes / (double)(1L << 10)).ToString("0", Culture) + " KB" : bytes + " B";
    }

    /// <summary>Short confirmations that slide in at the bottom right and leave on their own.</summary>
    /// <summary>
    /// A row's indent with a faint vertical line for each open level above it (under that level's fold arrow), so the
    /// nesting of a tree reads at a glance. It stretches to the row's height, so the lines run on from row to row.
    /// </summary>
    internal sealed class MixerIndent : VisualElement
    {
        private static readonly Color DarkSkin = new Color(1f, 1f, 1f, 0.14f);
        private static readonly Color LightSkin = new Color(0f, 0f, 0f, 0.2f);
        private int levels;
        private float step, offset;

        public MixerIndent(string className)
        {
            AddToClassList(className);
            pickingMode = PickingMode.Ignore;
            style.alignSelf = Align.Stretch;
            style.flexShrink = 0;
            generateVisualContent += Draw;
        }

        /// <summary><paramref name="levels"/> lines, the first at <paramref name="offset"/>, one every <paramref name="step"/> points.</summary>
        public void Set(float width, int levels, float step, float offset)
        {
            style.width = width;
            if (levels == this.levels && Mathf.Approximately(step, this.step) && Mathf.Approximately(offset, this.offset)) return;
            this.levels = levels;
            this.step = step;
            this.offset = offset;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            float height = contentRect.height;
            if (levels <= 0 || float.IsNaN(height) || height <= 0f) return;
            var painter = context.painter2D;
            painter.strokeColor = UnityEditor.EditorGUIUtility.isProSkin ? DarkSkin : LightSkin;
            // Guides closer than 6 points would read as a grey band: fainter, so each still shows on its own.
            if (step < 6f) painter.strokeColor = new Color(painter.strokeColor.r, painter.strokeColor.g, painter.strokeColor.b, painter.strokeColor.a * 0.5f);
            painter.lineWidth = 1f;
            for (int i = 0; i < levels; i++)
            {
                // Each level rounded as the rows round their indent (a step of a fraction of a point keeps them aligned).
                float x = Mathf.Round(i * step) + Mathf.Round(offset) + 0.5f;
                painter.BeginPath();
                painter.MoveTo(new Vector2(x, 0f));
                painter.LineTo(new Vector2(x, height));
                painter.Stroke();
            }
        }
    }

    internal sealed class MixerToasts : VisualElement
    {
        public MixerToasts()
        {
            AddToClassList("mx-toasts");
            pickingMode = PickingMode.Ignore;
        }

        public void Show(string text, bool error = false)
        {
            if (childCount > 0 && this[childCount - 1] is VisualElement newest && newest.userData is Shown shown && shown.Text == text && shown.Error == error && !newest.ClassListContains("mx-toast--leave"))
            {
                shown.Dismissal.ExecuteLater(error ? 7000 : 2600);
                return;
            }
            // A note is read, not clicked (but for its close button): what lies under it stays in reach. "Cut Hat" over a row
            // took the click that was to choose where Ctrl+V pastes.
            var toast = new VisualElement { pickingMode = PickingMode.Ignore };
            toast.AddToClassList("mx-toast");
            if (error) toast.AddToClassList("mx-toast--error");
            var icon = new VectorIcon(error ? IconGlyph.Close : IconGlyph.Check) { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("mx-toast__icon");
            toast.Add(icon);
            toast.Add(MixerUi.Text(text, "mx-toast__text"));
            toast.Add(MixerUi.Icon(IconGlyph.Close, "Dismiss", () => Dismiss(toast), "mx-toast__close"));
            while (childCount >= 3) RemoveAt(0);
            Add(toast);
            MixerUi.Enter(toast, "mx-toast--enter", 20);
            var dismissal = toast.schedule.Execute(() => Dismiss(toast)).StartingIn(error ? 7000 : 2600);
            toast.userData = new Shown { Text = text, Error = error, Dismissal = dismissal };
        }

        /// <summary>
        /// A question that stays until answered (two buttons acting on press, the toast leaving at once) or closed (the close
        /// button answers <paramref name="no"/>). The answers run on the next editor frame, after the toast has gone.
        /// </summary>
        public VisualElement Ask(string text, string yes, Action onYes, string no, Action onNo)
        {
            var toast = new VisualElement();
            toast.AddToClassList("mx-toast");
            toast.AddToClassList("mx-toast--ask");
            var icon = new VectorIcon(IconGlyph.Link);
            icon.AddToClassList("mx-toast__icon");
            toast.Add(icon);
            var column = new VisualElement();
            column.AddToClassList("mx-toast__body");
            column.Add(MixerUi.Text(text, "mx-toast__text"));
            var actions = new VisualElement();
            actions.AddToClassList("mx-toast__actions");
            void Answer(Action action)
            {
                if (toast.ClassListContains("mx-toast--leave")) return;
                Dismiss(toast);
                if (action != null) UnityEditor.EditorApplication.delayCall += () => action();
            }
            actions.Add(MixerUi.Pill(yes, () => Answer(onYes), "primary"));
            actions.Add(MixerUi.Pill(no, () => Answer(onNo), "ghost"));
            column.Add(actions);
            toast.Add(column);
            toast.Add(MixerUi.Icon(IconGlyph.Close, no, () => Answer(onNo), "mx-toast__close"));
            while (childCount >= 3) RemoveAt(0);
            Add(toast);
            MixerUi.Enter(toast, "mx-toast--enter", 20);
            return toast;
        }

        private sealed class Shown { public string Text; public bool Error; public IVisualElementScheduledItem Dismissal; }

        private static void Dismiss(VisualElement toast)
        {
            if (toast.parent == null || toast.ClassListContains("mx-toast--leave")) return;
            toast.AddToClassList("mx-toast--leave");
            toast.schedule.Execute(() => toast.RemoveFromHierarchy()).StartingIn(240);
        }
    }
}
