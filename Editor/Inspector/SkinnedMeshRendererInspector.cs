using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Orbiters.Toolkit.Editor;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// Unity's Skinned Mesh Renderer inspector with Blender's shape key and vertex group panels under it: the
    /// blendshapes as a list with their values, add, duplicate, rename, mirror and delete (through a Mixer session,
    /// written to the mesh asset on Commit), and the bones and vertex groups with Paint, which enters Weight paint on
    /// that channel. Each shape's target button lists where it is used: the animations animating it on this renderer, the
    /// animator controllers playing those, and what other tools tell (MCB's corrective shapes, VRCFury's BlendShape Links).
    /// Unity's own inspector is drawn as it is, its BlendShapes foldout folded.
    /// </summary>
    [CustomEditor(typeof(SkinnedMeshRenderer)), CanEditMultipleObjects]
    internal sealed class SkinnedMeshRendererInspector : UnityEditor.Editor
    {
        private static readonly Type BuiltinType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.SkinnedMeshRendererEditor");
        // Unity's inspector draws the bounds handle of its Edit Bounds button in its own OnSceneGUI.
        private static readonly MethodInfo BuiltinSceneGui = BuiltinType?.GetMethod("OnSceneGUI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        // Loaded on first use: Unity refuses asset loads while a ScriptableObject (this editor) is being constructed.
        private static StyleSheet style;
        private static StyleSheet Style => style != null ? style : style = AssetDatabase.LoadAssetAtPath<StyleSheet>(MixerInfo.BasePath + "/Editor/UI/mixer.uss");
        // How many vertices each bone weighs, per mesh and per state of its Mixer session (painting changes them).
        private static readonly Dictionary<int, (long state, int[] counts)> BoneVertexCounts = new Dictionary<int, (long, int[])>();

        private UnityEditor.Editor builtin;
        private VisualElement root, shapesList, groupsList;
        private ScrollView shapesScroll;
        private Label shapesCount, groupsCount, shapesHint;
        private Button commitPill, revertPill;
        private TextField groupSearch, shapeSearch;
        private MixerSearch groupSearchOptions, shapeSearchOptions;
        private string activeShape;
        private string shownShapes, shownGroups;
        // The shape whose uses are listed under its row, the list, and whether the project's contents were all read.
        private string usesShape;
        private VisualElement usesPanel;
        private bool usesComplete;
        // The lookup threw: nothing it says is known, and index updates do not repeat it (Retry does).
        private bool usesFailed;
        private UnityEngine.Object lastUsePressed;
        private double lastUsePressTime;

        private SkinnedMeshRenderer Renderer => target as SkinnedMeshRenderer;

        private void OnEnable()
        {
            if (BuiltinType != null && targets.All(t => t != null))
            {
                builtin = CreateEditor(targets, BuiltinType);
                var weights = builtin != null ? builtin.serializedObject.FindProperty("m_BlendShapeWeights") : null;
                if (weights != null && targets.Length == 1) weights.isExpanded = false;
            }
        }

        private void OnDisable()
        {
            MixerSession.Edited -= OnSessionEdited;
            MixerSceneTool.Changed -= Refresh;
            AssetContentIndex.Updated -= OnContentIndexUpdated;
            if (builtin != null) DestroyImmediate(builtin);
            builtin = null;
        }

        private void OnSceneGUI()
        {
            if (builtin == null || BuiltinSceneGui == null) return;
            try { BuiltinSceneGui.Invoke(builtin, null); }
            catch (TargetInvocationException e) { Debug.LogException(e.InnerException ?? e); }
        }

        public override VisualElement CreateInspectorGUI()
        {
            root = new VisualElement();
            root.Add(new IMGUIContainer(() =>
            {
                if (builtin != null) builtin.OnInspectorGUI();
                else DrawDefaultInspector();
            }));
            if (targets.Length != 1 || Renderer == null) return root;
            // Unity asks the Inspector tabs hidden behind others too: their panels are built once on screen.
            root.WhenShown(() => { if (this != null && Renderer != null) BuildPanels(); });
            return root;
        }

        private void BuildPanels()
        {
            if (Style != null) root.styleSheets.Add(Style);
            Orbiters.Mixer.Editor.MixerAccent.Apply(root);
            if (!EditorGUIUtility.isProSkin) root.AddToClassList("mx-skin-light");
            root.Add(BuildShapeKeys());
            root.Add(BuildVertexGroups());
            MixerSession.Edited += OnSessionEdited;
            MixerSceneTool.Changed += Refresh;
            AssetContentIndex.Updated += OnContentIndexUpdated;
            root.schedule.Execute(Refresh).Every(400);
            Refresh();
        }

        // ---- Shape keys -------------------------------------------------------------------------------------------------

        private VisualElement BuildShapeKeys()
        {
            var card = Card("SHAPE KEYS", "Blendshapes, as Blender's shape keys: values, new, duplicate, mirror, rename (double-click) and delete. Changes other than values go through Mixer and reach the mesh asset on Commit.", out shapesCount, out var body);
            shapeSearch = new TextField();
            shapeSearch.AddToClassList("mx-field");
            shapeSearch.AddToClassList("mx-inspector__search");
            shapeSearch.tooltip = "Search the shapes";
            shapeSearch.RegisterValueChangedCallback(_ => { shownShapes = null; RefreshShapes(); });
            shapeSearchOptions = new MixerSearch(shapeSearch, "Shapes", () => { shownShapes = null; RefreshShapes(); });
            body.Add(shapeSearch);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            scroll.AddToClassList("mx-inspector__scroll");
            shapesList = MixerUi.Box("mx-inspector__list");
            scroll.Add(shapesList);
            shapesScroll = scroll;
            scroll.verticalScroller.valueChanged += _ => FillShown();
            scroll.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => FillShown());
            // The uses listed under a row closed: the rows below move up into view.
            shapesList.RegisterCallback<GeometryChangedEvent>(_ => FillShown());
            body.Add(scroll);
            var tools = MixerUi.Row("mx-inspector__tools");
            tools.Add(MixerUi.Pill("New", NewShape, "accent", IconGlyph.Plus, "A new, empty blendshape: Sculpt mode gives it its shape"));
            tools.Add(MixerUi.Pill("Sculpt", () => SculptShape(activeShape), "ghost", IconGlyph.Sculpt, "Sculpt the selected shape's deltas in the Scene view (the base mesh when none is selected)"));
            tools.Add(MixerUi.Spacer());
            revertPill = MixerUi.Pill("Revert", () => { var t = MixerSession.TargetOf(Renderer); if (t != null && MixerConfirm.Revert(t) > 0) MixerModes.Notify("Reverted " + Renderer.name); }, "ghost", null, "The renderer's own mesh back; Mixer's edits are dropped (asks first when there are any)", destructive: true);
            commitPill = MixerUi.Pill("Commit", () => { var t = MixerSession.TargetOf(Renderer); if (t != null) { var mesh = MixerSession.Commit(t); MixerModes.Notify(mesh != null ? "Committed " + Renderer.name : "Nothing to commit"); } }, "primary", IconGlyph.Check, "Save Mixer's edits of this mesh as its mesh asset, in one Undo step");
            tools.Add(revertPill);
            tools.Add(commitPill);
            body.Add(tools);
            shapesHint = MixerUi.Text(string.Empty, "mx-inspector__hint");
            body.Add(shapesHint);
            return card;
        }

        // The mesh's shape names, read once per mesh (each read makes new strings, and the panel looks twice a second).
        private string[] meshNames;
        private int meshNamesOf, meshNamesCount = -1;

        private IReadOnlyList<string> ShapeNames()
        {
            var session = MixerSession.TargetOf(Renderer);
            if (session != null && session.Alive) return session.Document.ShapeOrder;
            var mesh = Renderer.sharedMesh;
            if (mesh == null) return Array.Empty<string>();
            if (meshNames == null || meshNamesOf != mesh.GetInstanceID() || meshNamesCount != mesh.blendShapeCount)
            {
                meshNames = new string[mesh.blendShapeCount];
                for (int i = 0; i < meshNames.Length; i++) meshNames[i] = mesh.GetBlendShapeName(i);
                meshNamesOf = mesh.GetInstanceID();
                meshNamesCount = meshNames.Length;
            }
            return meshNames;
        }

        // A row's parts and the weight it shows, so a refresh touches only rows whose weight changed.
        private sealed class ShapeRowParts
        {
            public VisualElement Row;
            /// <summary>Its label, slider, digits and buttons are made (only once it is in view).</summary>
            public bool Filled;
            public Slider Slider;
            public TextField Value;
            public int Index;
            public float Shown = float.NaN;
            public bool Editing;
        }

        private readonly List<ShapeRowParts> shapeRows = new List<ShapeRowParts>();
        // What the list was built from, cheaply: the full key (every name) is only made when this changes.
        private long shapesState = long.MinValue;
        private string shownHint;

        private void RefreshShapes()
        {
            var renderer = Renderer;
            var session = MixerSession.TargetOf(renderer);
            var names = ShapeNames();
            var mesh = renderer.sharedMesh;
            string layer = session != null && session.Alive ? session.Document.Layer : null;
            var search = shapeSearchOptions.Pattern;
            string filter = search.IsEmpty ? string.Empty : search.Text + (search.IsRegex ? "\u0001r" : "") + (search.MatchCase ? "\u0001c" : "");
            long state = unchecked((mesh != null ? mesh.GetInstanceID() : 0) * 7919L + (session != null && session.Alive ? session.Document.Revision : -1) * 104729L
                                   + names.Count * 31L + (layer != null ? layer.GetHashCode() : 0) + ((long)filter.GetHashCode() << 32));
            if (state != shapesState)
            {
                shapesState = state;
                var key = new System.Text.StringBuilder();
                // The picked shape is not part of the key: a click only moves the highlight, the list stays.
                key.Append(mesh != null ? mesh.GetInstanceID() : 0).Append('|').Append(layer).Append('|').Append(filter).Append('|');
                foreach (string name in names) key.Append(name).Append(';');
                if (key.ToString() != shownShapes)
                {
                    shownShapes = key.ToString();
                    shapesList.Clear();
                    shapeRows.Clear();
                    if (names.Count == 0) shapesList.Add(MixerUi.Text(mesh == null ? "No mesh." : "No blendshapes yet: New makes one.", "mx-caption"));
                    int listed = 0;
                    foreach (string name in names)
                    {
                        if (!search.Matches(name)) continue;
                        int index = mesh != null ? mesh.GetBlendShapeIndex(name) : -1;
                        var row = MixerUi.Box("mx-shape");
                        row.name = name;
                        row.userData = index;
                        row.EnableInClassList("mx-shape--editing", name == layer);
                        shapesList.Add(row);
                        shapeRows.Add(new ShapeRowParts { Row = row, Index = index });
                        listed++;
                    }
                    if (names.Count > 0 && listed == 0) shapesList.Add(MixerUi.Text("Nothing matches.", "mx-caption"));
                    FillShown();
                    PlaceUses();
                }
                shapesCount.text = names.Count == 0 ? string.Empty : names.Count + (names.Count == 1 ? " shape" : " shapes");
            }
            // Values follow the renderer (an animation, another inspector); the shape Mixer edits shows the weight it is
            // shown at through the working vertices (100 % unless its slider tried another). Only rows whose weight changed
            // are touched.
            foreach (var parts in shapeRows)
            {
                parts.Row.EnableInClassList("mx-shape--on", (string)parts.Row.name == activeShape);
                if (!parts.Filled) continue;
                int index = parts.Index;
                bool editing = (string)parts.Row.name == layer;
                if (!editing && (index < 0 || mesh == null || index >= mesh.blendShapeCount)) continue;
                float weight = editing ? session.Document.LayerWeight * 100f : renderer.GetBlendShapeWeight(index);
                // The slider and digits moved since (dragged, typed) count too: an Undo back to the weight last shown restores them.
                if (weight == parts.Shown && editing == parts.Editing && (parts.Slider == null || Math.Abs(parts.Slider.value - weight) <= 0.001f)) continue;
                parts.Shown = weight;
                parts.Editing = editing;
                if (parts.Slider != null)
                {
                    FitRange(parts.Slider, weight);
                    if (Math.Abs(parts.Slider.value - weight) > 0.001f) parts.Slider.SetValueWithoutNotify(weight);
                    parts.Slider.tooltip = SliderTip(index, editing);
                }
                // Never under the user's typing: a field being edited keeps its text until Enter, Escape or focus loss.
                if (parts.Value != null && !Typing(parts.Value)) parts.Value.SetValueWithoutNotify(WeightText(weight));
            }
            bool edits = session != null && session.Alive && session.Document.Changed;
            var shown = session != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (commitPill.style.display != shown) { commitPill.style.display = shown; revertPill.style.display = shown; }
            commitPill.SetEnabled(edits);
            string hint = session == null ? "Mixer opens this mesh when you add or sculpt a shape; nothing changes the mesh asset until Commit."
                : layer != null ? (edits ? "Sculpt mode shapes '" + layer + "' (its slider tries weights; a stroke shows it whole). Commit writes the edits to the mesh asset." : null)
                : edits ? "Edits of the base mesh wait for Commit." : "Open in Mixer: pick a shape and Sculpt, or sculpt the base mesh.";
            if (hint == null) hint = "Sculpt mode shapes '" + layer + "' (its slider tries weights; a stroke shows it whole).";
            if (hint != shownHint) { shownHint = hint; shapesHint.text = hint; }
        }

        // The rows in view (and a few around) get their content; the others stay empty boxes of the same height until they are
        // scrolled to: a face mesh has hundreds of shapes, some twenty elements each, and shows eleven.
        private const int RowHeight = 24, RowsAround = 3, ListHeight = 264;

        private void FillShown()
        {
            if (shapesScroll == null || Renderer == null) return;
            float height = shapesScroll.contentViewport.layout.height;
            float top = shapesScroll.scrollOffset.y - RowsAround * RowHeight;
            float bottom = shapesScroll.scrollOffset.y + (height > 0f ? height : ListHeight) + RowsAround * RowHeight;
            string layer = null;
            for (int i = 0; i < shapeRows.Count; i++)
            {
                var parts = shapeRows[i];
                if (parts.Filled) continue;
                // Rows just made are not laid out yet: one follows the other.
                float y = parts.Row.layout.height > 0f ? parts.Row.layout.y : i * RowHeight;
                if (y + RowHeight < top || y > bottom) continue;
                if (layer == null) { var session = MixerSession.TargetOf(Renderer); layer = session != null && session.Alive ? session.Document.Layer ?? string.Empty : string.Empty; }
                FillRow(parts.Row, parts.Row.name, parts.Index, parts.Row.name == layer);
                parts.Slider = parts.Row.Q<Slider>(className: "mx-shape__slider");
                parts.Value = parts.Row.Q<TextField>(className: "mx-shape__value");
                parts.Filled = true;
            }
        }

        private void FillRow(VisualElement row, string name, int index, bool editing)
        {
            row.Add(MixerUi.Box("mx-shape__dot", PickingMode.Ignore));
            // Picked (not ignored) so a name cut short shows whole in its tooltip; presses still reach the row.
            var label = MixerUi.Text(name, "mx-shape__name");
            row.Add(label);
            var rename = new TextField { value = name };
            rename.AddToClassList("mx-shape__rename");
            MixerUi.Show(rename, false);
            row.Add(rename);
            var slider = new Slider(0f, 100f);
            var session = MixerSession.TargetOf(Renderer);
            float shown = editing && session != null ? session.Document.LayerWeight * 100f : index >= 0 ? Renderer.GetBlendShapeWeight(index) : 0f;
            FitRange(slider, shown);
            slider.SetValueWithoutNotify(shown);
            slider.AddToClassList("mx-shape__slider");
            slider.tooltip = SliderTip(index, editing);
            // The weight in digits, typed into directly (Enter or leaving the field applies it, through the slider: the same
            // Undo and session handling; Escape puts the shown weight back). It follows the slider live.
            var value = new TextField { value = editing || index >= 0 ? WeightText(shown) : "new", isDelayed = true };
            value.AddToClassList("mx-shape__value");
            value.tooltip = "The weight: click to type one (Enter applies, Escape cancels)";
            slider.RegisterValueChangedCallback(evt =>
            {
                var target = MixerSession.TargetOf(Renderer);
                // The edited shape, or one only Mixer has (not on the working mesh, so the renderer cannot weigh it): shown
                // at the weight through the working vertices, the latter becoming the edited shape.
                if (target != null && target.Alive && (name == target.Document.Layer || index < 0))
                {
                    if (name != target.Document.Layer)
                    {
                        if (!target.Document.HasShape(name)) return;
                        MixerSession.SetLayer(target, name, false);
                        activeShape = name;
                    }
                    MixerSession.SetLayerWeight(target, evt.newValue / 100f);
                    if (!Typing(value)) value.SetValueWithoutNotify(WeightText(evt.newValue));
                    return;
                }
                if (index < 0) return;
                Undo.RecordObject(Renderer, "Shape key " + name);
                Renderer.SetBlendShapeWeight(index, evt.newValue);
                if (!Typing(value)) value.SetValueWithoutNotify(WeightText(evt.newValue));
            });
            row.Add(slider);
            // Any weight Unity takes (past 0..100 too, as its own inspector's field): the slider widens to show it. A
            // field left unchanged or holding no number applies nothing.
            void Apply(string text)
            {
                if (!TryWeight(text, out float typed)) { value.SetValueWithoutNotify(WeightText(slider.value)); return; }
                if (Math.Abs(typed - slider.value) < 0.0001f) { value.SetValueWithoutNotify(WeightText(typed)); return; }
                FitRange(slider, typed);
                slider.value = typed;
                value.SetValueWithoutNotify(WeightText(slider.value));
            }
            value.RegisterValueChangedCallback(evt => Apply(evt.newValue));
            value.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Escape) return;
                value.SetValueWithoutNotify(WeightText(slider.value));
                value.Blur();
                evt.StopPropagation();
            }, TrickleDown.TrickleDown);
            // A click selects the digits, ready to be typed over.
            value.RegisterCallback<FocusInEvent>(_ => value.schedule.Execute(() => value.SelectAll()));
            row.Add(value);
            var uses = MixerUi.Icon(IconGlyph.Target, "Where it is used: animations, animator controllers, MCB's corrective shapes, VRCFury's BlendShape Links", () => ToggleUses(name), "mx-shape__target");
            uses.EnableInClassList("mx-shape__target--on", name == usesShape);
            row.Add(uses);
            row.Add(MixerUi.Icon(IconGlyph.Sculpt, "Sculpt this shape in the Scene view", () => SculptShape(name), "mx-shape__sculpt"));
            row.Add(MixerUi.Icon(IconGlyph.Layers, "Duplicate", () => DuplicateShape(name)));
            row.Add(MixerUi.Icon(IconGlyph.Mirror, "Mirror the +X side onto -X", () => WithSession(t => MixerSession.MirrorShape(t, name, true), "mirror " + name)));
            row.Add(MixerUi.Icon(IconGlyph.Trash, "Delete", () => WithSession(t => { MixerSession.DeleteShape(t, name); if (activeShape == name) activeShape = null; }, "delete " + name)));
            row.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || evt.target is Button || evt.target is Slider || InField(evt.target, value) || rename.resolvedStyle.display == DisplayStyle.Flex) return;
                activeShape = name;
                foreach (var other in shapesList.Children()) other.EnableInClassList("mx-shape--on", other.name == activeShape);
            });
            bool renaming = false;
            row.RegisterCallback<ClickEvent>(evt =>
            {
                if (evt.clickCount != 2 || evt.target is Button || evt.target is Slider || InField(evt.target, value)) return;
                renaming = true;
                MixerUi.Show(label, false);
                MixerUi.Show(rename, true);
                rename.value = name;
                rename.Focus();
                rename.SelectAll();
            });
            // Escape hides the field, whose focus-out then comes too: only the first of the two counts.
            void Commit(bool apply)
            {
                if (!renaming) return;
                renaming = false;
                MixerUi.Show(rename, false);
                MixerUi.Show(label, true);
                string to = rename.value.Trim();
                if (apply && to.Length > 0 && to != name) WithSession(t => { MixerSession.RenameShape(t, name, to); if (activeShape == name) activeShape = to; }, "rename " + name);
            }
            rename.RegisterCallback<FocusOutEvent>(_ => Commit(true));
            rename.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) { Commit(true); evt.StopPropagation(); }
                else if (evt.keyCode == KeyCode.Escape) { Commit(false); evt.StopPropagation(); }
            }, TrickleDown.TrickleDown);
        }

        // Whether an event's target is the weight field or inside it (its text input).
        private static bool InField(IEventHandler target, VisualElement field) => target is VisualElement element && (element == field || field.Contains(element));

        // The field has the keyboard: the user is typing, its text is theirs until they apply or cancel it.
        private static bool Typing(TextField field) => field.focusController != null && field.focusController.focusedElement is VisualElement focused && (focused == field || field.Contains(focused));

        // Whole weights as whole numbers (the slider's usual), others to a tenth: as narrow as the digits were.
        private static string WeightText(float weight) =>
            Math.Abs(weight - Mathf.Round(weight)) < 0.05f ? Mathf.Round(weight).ToString("0", System.Globalization.CultureInfo.InvariantCulture) : weight.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// A typed weight: a number or a sum Unity's number fields take ("50+10", "100/3"). Its one comma or one point is
        /// the decimal separator ("12,5" and "12.5" are both 12.5, "1,000" is 1); text holding both, or several of either
        /// ("1.000,5", "1,000,000"), is refused rather than guessed: nothing is applied.
        /// </summary>
        internal static bool TryWeight(string text, out float weight)
        {
            weight = 0f;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            int separators = text.Count(c => c == ',' || c == '.');
            if (separators > 1) return false;
            text = text.Replace(',', '.');
            if (!float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out weight) && !ExpressionEvaluator.Evaluate(text, out weight)) return false;
            return !float.IsNaN(weight) && !float.IsInfinity(weight);
        }

        private static string SliderTip(int index, bool editing) =>
            editing ? "Mixer edits this shape: the slider shows it at that weight; a stroke shows it whole again"
            : index < 0 ? "A shape only Mixer has until Commit: the slider makes it the edited shape and shows it at that weight"
            : "The shape's weight on the renderer";

        private void NewShape()
        {
            WithSession(t =>
            {
                var names = new HashSet<string>(t.Document.ShapeOrder);
                string name = "Key " + (names.Count + 1);
                for (int n = names.Count + 1; names.Contains(name); n++) name = "Key " + n;
                MixerSession.SetLayer(t, name, createIfMissing: true);
                activeShape = name;
                MixerModes.Notify("New shape key " + name + ": Sculpt mode shapes it.");
            }, "add a shape key");
        }

        private void DuplicateShape(string from)
        {
            WithSession(t =>
            {
                var names = new HashSet<string>(t.Document.ShapeOrder);
                string to = from + " copy";
                for (int n = 2; names.Contains(to); n++) to = from + " copy " + n;
                MixerSession.DuplicateShape(t, from, to);
                activeShape = to;
            }, "duplicate " + from);
        }

        private void SculptShape(string name)
        {
            WithSession(t =>
            {
                if (name != null && t.Document.HasShape(name)) MixerSession.SetLayer(t, name, false);
                else if (name == null) MixerSession.SetLayer(t, null, false);
                MixerModes.Enter(MixerMode.Sculpt, t);
            }, "sculpt");
        }

        private void WithSession(Action<EditTarget> action, string what)
        {
            var renderer = Renderer;
            var session = MixerSession.TargetOf(renderer);
            if (session == null)
            {
                // A prefab asset in the Project: Mixer's working copy would never be saved there.
                if (EditorUtility.IsPersistent(renderer)) { MixerModes.Notify("Mixer edits meshes in a scene: put the prefab in one and edit that instance."); return; }
                if (!MixerSession.CanEdit(renderer, out string reason)) { MixerModes.Notify(reason); return; }
                session = MixerSession.Edit(renderer);
                MixerSceneTool.FocusTarget = session;
            }
            try { action(session); }
            catch (Exception e) { Debug.LogException(e); MixerModes.Notify("Could not " + what + ": " + e.Message); }
            Refresh();
        }

        // ---- Vertex groups -------------------------------------------------------------------------------------------

        private VisualElement BuildVertexGroups()
        {
            var card = Card("VERTEX GROUPS", "The bones this mesh is skinned to and Mixer's own vertex groups, as Blender's vertex groups: Paint enters Weight paint on one; the window's Weights page manages the groups.", out groupsCount, out var body);
            groupSearch = new TextField();
            groupSearch.AddToClassList("mx-field");
            groupSearch.AddToClassList("mx-inspector__search");
            groupSearch.tooltip = "Search bones and groups";
            groupSearch.RegisterValueChangedCallback(_ => { shownGroups = null; RefreshGroups(); });
            groupSearchOptions = new MixerSearch(groupSearch, "Groups", () => { shownGroups = null; RefreshGroups(); });
            body.Add(groupSearch);
            groupsList = MixerUi.Box("mx-inspector__list");
            // The list has no scroll view of its own: its rows come into view with the Inspector's.
            groupsList.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                inspectorScroll = groupsList.GetFirstAncestorOfType<ScrollView>();
                if (inspectorScroll != null) inspectorScroll.verticalScroller.valueChanged += OnInspectorScrolled;
            });
            groupsList.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (inspectorScroll != null) inspectorScroll.verticalScroller.valueChanged -= OnInspectorScrolled;
                inspectorScroll = null;
            });
            groupsList.RegisterCallback<GeometryChangedEvent>(_ => FillGroups());
            root.RegisterCallback<GeometryChangedEvent>(_ => FillGroups());
            body.Add(groupsList);
            var tools = MixerUi.Row("mx-inspector__tools");
            tools.Add(MixerUi.Pill("New group", () => WithSession(t =>
            {
                string name = "Group " + (t.Document.Groups.Count + 1);
                for (int n = t.Document.Groups.Count + 1; t.Document.Group(name) != null; n++) name = "Group " + n;
                MixerSession.AddGroup(t, name);
                PaintChannel(t, WeightChannel.OfGroup(name));
            }, "add a vertex group"), "accent", IconGlyph.Plus, "A new vertex group (kept beside the committed mesh); Weight paint fills it"));
            tools.Add(MixerUi.Pill("Weight paint", () => WithSession(t => MixerModes.Enter(MixerMode.Weights, t), "weight paint"), "ghost", IconGlyph.Weights, "Weight paint mode on this mesh"));
            body.Add(tools);
            return card;
        }

        private void RefreshGroups()
        {
            var renderer = Renderer;
            var mesh = renderer.sharedMesh;
            var session = MixerSession.TargetOf(renderer);
            var bones = renderer.bones ?? Array.Empty<Transform>();
            var groups = session != null && session.Alive ? session.Document.Groups.Select(g => g.Name).ToList() : new List<string>();
            var search = groupSearchOptions.Pattern;
            string filter = search.IsEmpty ? string.Empty : search.Text + (search.IsRegex ? "\u0001r" : "") + (search.MatchCase ? "\u0001c" : "");
            var channel = session != null && MixerSceneTool.FocusTarget == session && MixerSceneTool.Mode == MixerMode.Weights ? MixerSceneTool.ChannelOn(session) : WeightChannel.None;
            // Painting gives a bone its first vertices (or takes its last): which bones weigh anything is part of the key.
            long state = session != null && session.Alive ? ((long)session.Document.Revision << 32) ^ ((long)MixerHistory.Cursor << 16) ^ MixerHistory.Count : 0L;
            var counts = VertexCounts(mesh, bones.Length, state);
            int weightedHash = 17;
            if (counts != null) for (int i = 0; i < counts.Length; i++) if (counts[i] > 0) weightedHash = unchecked(weightedHash * 31 + i);
            var key = new System.Text.StringBuilder();
            key.Append(mesh != null ? mesh.GetInstanceID() : 0).Append('|').Append(filter).Append('|').Append(channel.Bone).Append('|').Append(channel.Group).Append('|').Append(bones.Length).Append('|').Append(weightedHash).Append('|');
            foreach (string g in groups) key.Append(g).Append(';');
            if (key.ToString() == shownGroups) return;
            shownGroups = key.ToString();
            groupsList.Clear();
            unfilledGroups.Clear();
            int shown = 0;
            for (int i = 0; i < bones.Length; i++)
            {
                string name = bones[i] != null ? bones[i].name : "(missing bone " + i + ")";
                if (!search.Matches(name)) continue;
                if (counts != null && counts[i] == 0 && filter.Length == 0) continue;
                int bone = i;
                groupsList.Add(GroupRow(name, counts != null ? counts[i] : -1, "bone", !channel.IsNone && channel.Bone == bone && channel.Group == null, () => WithSession(t => PaintChannel(t, WeightChannel.OfBone(bone)), "paint " + name)));
                shown++;
            }
            foreach (string group in groups)
            {
                if (!search.Matches(group)) continue;
                string g = group;
                int count = session.Document.Group(g)?.Weights.Count ?? 0;
                groupsList.Add(GroupRow(g, count, "group", channel.Group == g, () => WithSession(t => PaintChannel(t, WeightChannel.OfGroup(g)), "paint " + g)));
                shown++;
            }
            // Rows as many as before leave the list's own size alone: the new ones say themselves when they are laid out.
            if (unfilledGroups.Count > 0) unfilledGroups[unfilledGroups.Count - 1].Row.RegisterCallback<GeometryChangedEvent>(_ => FillGroups());
            if (shown == 0) groupsList.Add(MixerUi.Text(bones.Length == 0 ? "Not skinned: no bones. New group makes a vertex group." : "Nothing matches.", "mx-caption"));
            int weighted = counts != null ? counts.Count(c => c > 0) : bones.Length;
            groupsCount.text = (bones.Length > 0 ? weighted + (weighted == 1 ? " bone" : " bones") : string.Empty) + (groups.Count > 0 ? (bones.Length > 0 ? " · " : string.Empty) + groups.Count + (groups.Count == 1 ? " group" : " groups") : string.Empty);
        }

        // As the shapes: the rows in the Inspector's view (and a few around) get their content, the others when scrolled to.
        private readonly List<(VisualElement Row, Action Fill)> unfilledGroups = new List<(VisualElement, Action)>();
        private ScrollView inspectorScroll;

        private void OnInspectorScrolled(float _) => FillGroups();

        private void FillGroups()
        {
            if (unfilledGroups.Count == 0 || groupsList.panel == null) return;
            var view = inspectorScroll != null ? inspectorScroll.contentViewport.worldBound : groupsList.panel.visualTree.worldBound;
            float around = RowsAround * RowHeight;
            unfilledGroups.RemoveAll(row =>
            {
                var at = row.Row.worldBound;
                // Not laid out yet: asked again once it is.
                if (!(at.height > 0f) || at.yMax < view.yMin - around || at.yMin > view.yMax + around) return false;
                row.Fill();
                return true;
            });
        }

        private VisualElement GroupRow(string name, int count, string kind, bool active, Action paint)
        {
            var row = MixerUi.Box("mx-group");
            row.name = name;
            row.EnableInClassList("mx-group--on", active);
            unfilledGroups.Add((row, () => FillGroup(row, name, count, kind, paint)));
            return row;
        }

        private static void FillGroup(VisualElement row, string name, int count, string kind, Action paint)
        {
            row.Add(MixerUi.Text(name, "mx-group__name"));
            if (count >= 0) row.Add(MixerUi.Text(count == 0 ? "no vertices" : MixerUi.Count(count), "mx-group__count"));
            row.Add(MixerUi.Text(kind, "mx-group__kind"));
            row.Add(MixerUi.Icon(IconGlyph.Weights, "Paint this " + kind + "'s weights", paint, "mx-group__paint"));
            MixerUi.Press(row, paint);
        }

        private static void PaintChannel(EditTarget target, WeightChannel channel)
        {
            MixerSceneTool.SetChannel(target, channel);
            MixerModes.Enter(MixerMode.Weights, target);
        }

        // How many vertices each bone weighs: once per mesh, again whenever its Mixer session changed (painting moves them).
        private static int[] VertexCounts(Mesh mesh, int bones, long state)
        {
            if (mesh == null || bones == 0) return null;
            int key = mesh.GetInstanceID();
            if (BoneVertexCounts.TryGetValue(key, out var cached) && cached.state == state && cached.counts.Length == bones) return cached.counts;
            try
            {
                var counts = new int[bones];
                var all = mesh.GetAllBoneWeights();
                for (int i = 0; i < all.Length; i++) { var w = all[i]; if (w.boneIndex >= 0 && w.boneIndex < bones && w.weight > 0f) counts[w.boneIndex]++; }
                if (BoneVertexCounts.Count > 64) BoneVertexCounts.Clear();
                BoneVertexCounts[key] = (state, counts);
                return counts;
            }
            catch (Exception) { return null; }
        }

        // Blendshape weights may go past 0..100 (Unity does not clamp them): the slider widens instead of clamping (to show a
        // weight set elsewhere or typed in its field).
        private static void FitRange(Slider slider, float weight)
        {
            float low = Mathf.Min(0f, weight), high = Mathf.Max(100f, weight);
            if (!Mathf.Approximately(slider.lowValue, low)) slider.lowValue = low;
            if (!Mathf.Approximately(slider.highValue, high)) slider.highValue = high;
        }

        // ---- Where a shape is used --------------------------------------------------------------------------------------

        private void ToggleUses(string shape)
        {
            if (usesShape == shape) { CloseUses(); return; }
            usesShape = shape;
            usesComplete = false;
            usesFailed = false;
            if (usesPanel == null) usesPanel = MixerUi.Box("mx-shape-uses");
            usesPanel.Clear();
            usesPanel.Add(MixerUi.Text("Looking\u2026", "mx-shape-uses__note"));
            PlaceUses();
            // The press shows at once; the search (the project's animations and controllers) runs a frame later.
            usesPanel.schedule.Execute(FillUses).StartingIn(16);
        }

        private void CloseUses()
        {
            usesShape = null;
            usesPanel?.RemoveFromHierarchy();
            PlaceUses();
        }

        // The list goes under its shape's row (again after the rows were rebuilt), the target buttons say which is open.
        private void PlaceUses()
        {
            VisualElement owner = null;
            foreach (var row in shapesList.Children())
            {
                if (row == usesPanel) continue;
                row.Q(className: "mx-shape__target")?.EnableInClassList("mx-shape__target--on", usesShape != null && row.name == usesShape);
                if (usesShape != null && row.name == usesShape && row.ClassListContains("mx-shape")) owner = row;
            }
            if (usesPanel == null) return;
            if (owner == null) { usesPanel.RemoveFromHierarchy(); return; }
            int at = shapesList.IndexOf(owner) + 1;
            if (usesPanel.parent == shapesList && shapesList.IndexOf(usesPanel) == at) return;
            usesPanel.RemoveFromHierarchy();
            shapesList.Insert(at, usesPanel);
        }

        private void OnContentIndexUpdated()
        {
            if (usesShape != null && !usesComplete && !usesFailed && root?.panel != null) FillUses();
        }

        private void FillUses()
        {
            if (usesShape == null || usesPanel == null || Renderer == null) return;
            List<AssetUsages.Use> uses;
            try
            {
                uses = AssetUsages.OfBlendshape(Renderer, usesShape, out usesComplete);
                usesFailed = false;
            }
            catch (Exception e)
            {
                // A failed lookup is no answer: never "nothing uses it" (that reads as safe to delete).
                Debug.LogException(e);
                usesFailed = true;
                usesComplete = false;
                usesPanel.Clear();
                usesPanel.Add(MixerUi.Text("Couldn't look for what uses it (" + e.GetBaseException().Message + "): this says nothing about whether it is used. The Mixer console has the details.", "mx-shape-uses__note"));
                var retry = MixerUi.Row("mx-shape-uses__actions");
                retry.Add(MixerUi.Pill("Retry", FillUses));
                usesPanel.Add(retry);
                return;
            }
            usesPanel.Clear();
            if (uses.Count == 0)
                usesPanel.Add(MixerUi.Text(usesComplete ? "No animation, animator controller, MCB corrective shape or VRCFury BlendShape Link uses it."
                    : "Nothing found yet: the project's animations are still being read (" + AssetContentIndex.Progress + ").", "mx-shape-uses__note"));
            foreach (var group in uses.GroupBy(u => u.Group))
            {
                var heading = MixerUi.Box("mx-shape-uses__group");
                heading.Add(MixerUi.Text(group.Key, "mx-shape-uses__group-name"));
                heading.Add(MixerUi.Text(group.Count().ToString(), "mx-shape-uses__group-count"));
                usesPanel.Add(heading);
                foreach (var use in group) usesPanel.Add(UseRow(use));
            }
            if (uses.Count > 0 && !usesComplete) usesPanel.Add(MixerUi.Text("Still reading the project's animations (" + AssetContentIndex.Progress + "): more may come.", "mx-shape-uses__note"));
        }

        // A click shows the place (in the Hierarchy or the Project) and keeps this inspector; a double click selects it.
        private VisualElement UseRow(AssetUsages.Use use)
        {
            var row = MixerUi.Box("mx-shape-use");
            var icon = new Image { image = use.Icon, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            icon.AddToClassList("mx-shape-use__icon");
            row.Add(icon);
            var texts = MixerUi.Box("mx-shape-use__texts", PickingMode.Ignore);
            texts.Add(MixerUi.Text(use.Title, "mx-shape-use__title"));
            if (!string.IsNullOrEmpty(use.Detail)) texts.Add(MixerUi.Text(use.Detail, "mx-shape-use__detail"));
            row.Add(texts);
            row.tooltip = use.Title + (string.IsNullOrEmpty(use.Detail) ? "" : "\n" + use.Detail) + "\nClick: show it \u00b7 double click: select it";
            MixerUi.Press(row, () =>
            {
                if (use.Target == null) return;
                double now = EditorApplication.timeSinceStartup;
                bool second = lastUsePressed == use.Target && now - lastUsePressTime < 0.4;
                lastUsePressed = use.Target;
                lastUsePressTime = now;
                if (second) Selection.activeObject = use.Target is Component component ? component.gameObject : use.Target;
                else MixerPing.Ping(use.Target);
            });
            return row;
        }

        // ---- Common -----------------------------------------------------------------------------------------------------

        // Changes of this renderer's session, or of the sessions: edits of other meshes leave the panels alone.
        private void OnSessionEdited(EditTarget target, SessionChange change)
        {
            if (target != null && target.Renderer != Renderer && (change & SessionChange.Sessions) == 0) return;
            Refresh();
        }

        private void Refresh()
        {
            if (root == null || Renderer == null || root.panel == null) return;
            // A stroke changes no shape or bone list: the panels catch up when it ends (MixerSceneTool.Changed).
            if (MixerSceneTool.Stroking) return;
            RefreshShapes();
            RefreshGroups();
        }

        private static VisualElement Card(string title, string tooltip, out Label count, out VisualElement body)
        {
            var card = MixerUi.Box("mx-inspector");
            var head = MixerUi.Row("mx-inspector__head");
            var label = MixerUi.Text(title, "mx-inspector__title");
            label.tooltip = tooltip;
            head.Add(label);
            count = MixerUi.Text(string.Empty, "mx-inspector__count");
            head.Add(count);
            var logo = new MixerLogo.Element { Color = new Color(0.235f, 0.949f, 0.604f) };
            logo.style.width = 14; logo.style.height = 14; logo.tooltip = "Mixer";
            head.Add(logo);
            card.Add(head);
            body = card;
            return card;
        }
    }
}
