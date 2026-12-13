using System;
using System.Collections.Generic;
using System.Linq;
using Orbiters.Toolkit.Editor;
using Orbiters.Toolkit.Editor.Animations;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor
{
    /// <summary>
    /// The Mixer Hierarchy: Unity's Hierarchy rebuilt on the Toolkit's virtual list, with search and kind filters,
    /// the selection in both directions, rename, drag to reparent and reorder (and into other windows' fields), prefab
    /// drops, visibility and picking switches, prefab and missing-script badges, Mixer's edits and the Blender link
    /// state per object (sent, excluded, edited in Blender), and a context menu that also sends objects to Blender or
    /// keeps them out, and opens Unity's GameObject menu.
    /// </summary>
    internal sealed partial class MixerHierarchyWindow : EditorWindow, IHasCustomMenu
    {
        private const string StyleSheetPath = MixerInfo.BasePath + "/Editor/UI/mixer.uss";
        private const string HierarchySheetPath = MixerInfo.BasePath + "/Editor/UI/hierarchy.uss";
        private const string CompactPref = "Orbiters.Mixer.Hierarchy.Compact";
        private const string ComponentsPref = "Orbiters.Mixer.Hierarchy.ShowComponents";
        private const string DotsPref = "Orbiters.Mixer.Hierarchy.ShowBlenderDots";
        private const float RowHeight = 24f, CompactRowHeight = 20f;
        private const int PersistedLimit = 2000;
        // The step each level of the tree is indented by: 14 points, narrower when the deepest open branch would take more
        // than IndentShare of the window's width or leave its name less than NameRoom points beside a row's own parts
        // (RowParts: fold arrow, active box, picture, the switches), down to MinIndentStep (guides fainter under 6).
        internal const float IndentStep = 14f, MinIndentStep = 4f, IndentShare = 0.4f, NameRoom = 120f, RowParts = 133f;

        [SerializeField] private string search = string.Empty;
        [SerializeField] private bool filterMeshes, filterSkinned, filterLights, filterCameras, filterPrefabs, filterMissing, filterInactive;
        // The open objects as GlobalObjectIds: instance IDs change from one editor start to the next, these do not.
        [SerializeField] private List<string> persistedExpanded = new List<string>();

        private readonly HierarchyModel model = new HierarchyModel();
        private readonly HierarchyFilter filter = new HierarchyFilter();
        private VisualElement root, dragLine;
        private Button filterButton;
        private Label filterCount;
        private VirtualList list;
        private TextField searchField;
        private MixerSearch searchOptions;
        private Label footer;
        private MixerToasts toasts;
        // Not kept across a script reload (Unity keeps a window's private fields): the rows must be built again first.
        // dirty: list the rows again; rebind: only bind the rows shown again.
        [NonSerialized] private bool dirty = true, rebind, visible = true, built;
        // The rows wait for a listing caused by an editor change (re-validating), not only by input.
        [NonSerialized] private bool changed = true;
        private int anchorId;
        // The row the keys step from: the one last clicked or stepped to (a range keeps the anchor as Unity's active object).
        private int cursorId;
        private int renamingId;
        // A rename just began: its row's field takes the keyboard when next bound, whatever text the reused field held.
        private bool renameFocus;
        // A selection this window made: its change needs no reveal (the row is on screen) nor a rebuild.
        [NonSerialized] private bool selectingHere;
        private double lastRebuild, lastPersist;
        private int persistedVersion = -1;
        // The indent step the rows are bound with, and the deepest level of the rows listed (folds and filters change it).
        [NonSerialized] private float indentStep = IndentStep;
        [NonSerialized] private int deepestLevel;

        // Read per row: kept here, read from EditorPrefs once per script session and written through.
        private static bool? compact, showComponents, showDots;
        private static bool Compact
        {
            get => compact ??= EditorPrefs.GetBool(CompactPref, false);
            set { compact = value; EditorPrefs.SetBool(CompactPref, value); }
        }
        private static bool ShowComponents
        {
            get => showComponents ??= EditorPrefs.GetBool(ComponentsPref, true);
            set { showComponents = value; EditorPrefs.SetBool(ComponentsPref, value); }
        }
        private static bool ShowDots
        {
            get => showDots ??= EditorPrefs.GetBool(DotsPref, false);
            set { showDots = value; EditorPrefs.SetBool(DotsPref, value); }
        }
        // Each refresh is checked against rows built from scratch, the differences logged (a debugging switch).
        private const string VerifyPref = "Orbiters.Mixer.Hierarchy.Verify";
        [NonSerialized] private bool verify;

        [MenuItem(MixerInfo.HierarchyMenuPath, priority = 2001)]
        public static void Open()
        {
            var window = GetWindow<MixerHierarchyWindow>();
            window.Show();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("Hierarchy", MixerLogo.TabIcon(), "Mixer Hierarchy");
            minSize = new Vector2(240f, 160f);
            verify = EditorPrefs.GetBool(VerifyPref, false);
            model.Forgotten += OnRowForgotten;
            // Scene objects' changes (Undo and Redo, hierarchy changes) come once a frame through the Toolkit's bus.
            EditorChangeBus.Changed += OnEditorChanges;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Selection.selectionChanged += OnSelectionChanged;
            AvatarObjectTools.Changed += OnToolsChanged;
            Orbiters.Toolkit.Editor.Refit.CustomBases.Changed += OnCustomBaseChanged;
            EditorSceneManager.sceneDirtied += OnSceneDirtied;
            EditorSceneManager.sceneSaved += OnSceneDirtied;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            PrefabStage.prefabStageOpened += OnPrefabStage;
            PrefabStage.prefabStageClosing += OnPrefabStage;
            SceneVisibilityManager.visibilityChanged += OnVisibilityChanged;
            SceneVisibilityManager.pickingChanged += OnVisibilityChanged;
            MixerLinkService.Changed += OnLinkChanged;
            MixerSession.Edited += OnSessionEdited;
            HierarchyVrchat.Changed += MarkRebind;
            BoneSubSelection.Changed += OnSubSelectionChanged;
            AnimationPathWatch.Changed += OnAnimationPaths;
            ObjectChangeEvents.changesPublished += OnObjectsCreated;
            HookUnity();
        }

        private void OnDisable()
        {
            model.Forgotten -= OnRowForgotten;
            EditorChangeBus.Changed -= OnEditorChanges;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Selection.selectionChanged -= OnSelectionChanged;
            AvatarObjectTools.Changed -= OnToolsChanged;
            Orbiters.Toolkit.Editor.Refit.CustomBases.Changed -= OnCustomBaseChanged;
            EditorSceneManager.sceneDirtied -= OnSceneDirtied;
            EditorSceneManager.sceneSaved -= OnSceneDirtied;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            PrefabStage.prefabStageOpened -= OnPrefabStage;
            PrefabStage.prefabStageClosing -= OnPrefabStage;
            SceneVisibilityManager.visibilityChanged -= OnVisibilityChanged;
            SceneVisibilityManager.pickingChanged -= OnVisibilityChanged;
            MixerLinkService.Changed -= OnLinkChanged;
            MixerSession.Edited -= OnSessionEdited;
            HierarchyVrchat.Changed -= MarkRebind;
            BoneSubSelection.Changed -= OnSubSelectionChanged;
            AnimationPathWatch.Changed -= OnAnimationPaths;
            ObjectChangeEvents.changesPublished -= OnObjectsCreated;
            UnhookUnity();
            HookPanel(null);
            DisposeEdgeScroll();
            PersistExpanded(force: true);
            ReleasePictures();
        }

        private void OnBecameVisible() { visible = true; MarkChanged(); }
        private void OnBecameInvisible() => visible = false;
        // Input in the window (a keystroke): list again from the kept facts.
        private void MarkDirty() => dirty = true;
        // The editor changed something: the next listing re-validates (HierarchyModel.RefreshAfterChange).
        private void MarkChanged() => dirty = changed = true;
        private void MarkRebind() => rebind = true;

        // What the editor changed this frame: the model makes stale what it touched (also while the window is hidden, so
        // nothing is missed), and the rows follow at the next tick.
        private void OnEditorChanges(EditorChanges changes)
        {
            var update = model.Apply(changes);
            if (update == HierarchyUpdate.Rows) MarkChanged();
            else if (update == HierarchyUpdate.Rebind) rebind = true;
        }

        // A scene saved or changed: its header's " *" (the objects' own changes come through the bus).
        private void OnSceneDirtied(Scene _) => rebind = true;
        // Scenes, Play mode and Prefab Mode change which objects there are: every object is met again.
        private void OnSceneOpened(Scene _, OpenSceneMode __) => ResetRows();
        private void OnSceneClosed(Scene _) => ResetRows();
        private void OnPrefabStage(PrefabStage _) => ResetRows();
        private void OnPlayModeChanged(PlayModeStateChange _) => ResetRows();
        private void ResetRows() { model.Reset(); MarkChanged(); }
        private void OnVisibilityChanged() { model.VisibilityChanged(); MarkChanged(); }
        private void OnToolsChanged() { model.ToolsChanged(); MarkChanged(); }
        // A custom base applied or reset: its name and update on the avatar's row.
        private void OnCustomBaseChanged(Transform _) { customBases.Clear(); model.ToolsChanged(); MarkChanged(); }
        private void OnLinkChanged() { model.LinkChanged(); MarkChanged(); }

        // Sessions began or ended: their renderers show a working copy (or the original again), which no change event
        // tells. Strokes and other edits of a session change nothing the rows show.
        private void OnSessionEdited(EditTarget target, SessionChange change)
        {
            if ((change & SessionChange.Sessions) == 0) return;
            if (target != null) { if (target.Renderer != null) model.MeshSwapped(target.Renderer.transform); }
            // The list of sessions changed as a whole: a session that ended no longer names its renderer.
            else model.MarkAllStale();
            MarkChanged();
        }

        // An edit made here, shown at the next tick: the rows shown are read again then, whether or not its change events
        // (a frame later) came first.
        private void MarkEdited()
        {
            model.ResyncShown();
            MarkChanged();
        }

        // An edit made here: its change events come a frame later, so the rows shown are read again now.
        private void RebuildAfterEdit()
        {
            changed = true;
            model.ResyncShown();
            RebuildNow();
        }

        // A rename or move elsewhere (Unity's Hierarchy, another tool) broke animations: asked here too, once. Later: a change
        // made here is asked about by the change itself.
        private void OnAnimationPaths() => EditorApplication.delayCall += AskUnasked;
        private void AskUnasked()
        {
            if (toasts == null || !visible) return;
            foreach (var notice in AnimationRepath.Unasked()) AnimationRepath.Ask(toasts, notice);
        }

        // After a rename or move made here: Update / Leave for the animations it would break.
        private void AskRepath(List<AnimationRepath.Captured> captured)
        {
            foreach (var notice in AnimationRepath.After(captured)) AnimationRepath.Ask(toasts, notice);
        }

        public void AddItemsToMenu(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Open Unity's Hierarchy"), false, HierarchyReplacement.OpenUnityHierarchy);
            menu.AddItem(new GUIContent("Replace Unity's Hierarchy"), HierarchyReplacement.Enabled, () => HierarchyReplacement.SetEnabled(!HierarchyReplacement.Enabled));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Compact rows"), Compact, () => { Compact = !Compact; ApplyDensity(); });
            menu.AddItem(new GUIContent("Component icons"), ShowComponents, () => { ShowComponents = !ShowComponents; RefreshRows(); });
            menu.AddItem(new GUIContent("Blender dots"), ShowDots, () => { ShowDots = !ShowDots; RefreshRows(); });

            AnimationRepath.AddWatchItem(menu);
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Expand all"), false, () => { foreach (var row in model.Rows.ToList()) if (row.Object != null && row.HasChildren) model.SetExpanded(row.InstanceId, true, true); RebuildNow(); });
            menu.AddItem(new GUIContent("Collapse all"), false, () => { model.CollapseAll(); RebuildNow(); });
        }

        public void CreateGUI()
        {
            root = rootVisualElement;
            root.Clear();
            root.AddToClassList("mx-root");
            root.AddToClassList("mxh-root");
            root.EnableInClassList("mxh-root--compact", Compact);
            foreach (string path in new[] { StyleSheetPath, HierarchySheetPath })
            {
                var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(path);
                if (sheet != null) root.styleSheets.Add(sheet);
                Orbiters.Mixer.Editor.MixerAccent.Apply(root);
            }
            root.focusable = true;
            RestoreExpanded();
            // Kept again only once the folds change: the model has not read this session's folds yet.
            persistedVersion = model.Version;
            BuildTopBar();
            list = new VirtualList(Compact ? CompactRowHeight : RowHeight, MakeRow, BindRow);
            // Rows with a picture, a light or the armature's bones take two lines, a VRChat avatar three (one each in compact rows).
            list.SpanOf = index => Lines(model[index]);
            list.RegisterCallback<GeometryChangedEvent>(_ => OnWidthChanged());
            // The list's pool grew (a taller window): rows of the old pool may still show items they no longer hold, at
            // their old places, until every row is bound again (VirtualList maps items to item % pool).
            list.Viewport.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (list.Rows.Count == pooledRows) return;
                pooledRows = list.Rows.Count;
                RefreshRows();
            });
            list.AddToClassList("mxh-list");
            root.Add(list);
            dragLine = MixerUi.Box("mxh-dragline", PickingMode.Ignore);
            MixerUi.Show(dragLine, false);
            list.Viewport.Add(dragLine);
            list.Viewport.AddManipulator(new ContextualMenuManipulator(BuildContextMenu));
            list.Viewport.RegisterCallback<PointerDownEvent>(OnViewportPointerDown);
            list.Viewport.RegisterCallback<PointerMoveEvent>(OnViewportPointerMove);
            list.Viewport.RegisterCallback<PointerUpEvent>(OnViewportPointerUp);
            list.Viewport.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            list.Viewport.RegisterCallback<DragPerformEvent>(OnDragPerform);
            list.Viewport.RegisterCallback<DragLeaveEvent>(_ => MixerUi.Show(dragLine, false));
            list.Viewport.RegisterCallback<DragExitedEvent>(_ => { MixerUi.Show(dragLine, false); EndDrag(); });
            // A drag resting at the list's top or bottom scrolls it (rows dragged here, assets from the Project), seen on its
            // way to whatever row, button or field is under the pointer; it stops when the drag leaves the window or ends.
            root.RegisterCallback<DragUpdatedEvent>(TrackEdgeDrag, TrickleDown.TrickleDown);
            root.RegisterCallback<DragLeaveEvent>(evt => { if (evt.target == root) StopEdgeScroll(); }, TrickleDown.TrickleDown);
            root.RegisterCallback<DragExitedEvent>(_ => StopEdgeScroll(), TrickleDown.TrickleDown);
            root.RegisterCallback<DragPerformEvent>(_ => StopEdgeScroll(), TrickleDown.TrickleDown);
            // Keys and Edit commands are heard at the panel's own root, not this window's: UIToolkit sends them to the focused
            // element, and with none (the window focused from its tab, after a rename or a search) to the panel's root, above
            // rootVisualElement, where they never reached the hierarchy (F2, Ctrl+C, Ctrl+V and Ctrl+D did nothing).
            HookPanel(root.panel);
            root.RegisterCallback<AttachToPanelEvent>(evt => HookPanel(evt.destinationPanel));
            root.RegisterCallback<DetachFromPanelEvent>(_ => HookPanel(null));
            footer = MixerUi.Text("", "mxh-footer");
            root.Add(footer);
            toasts = new MixerToasts();
            root.Add(toasts);
            popover = new HierarchyPopover();
            root.Add(popover);
            // A press anywhere, a scroll or a drag puts it away (its icon's own press shows it again with the new state).
            root.RegisterCallback<PointerDownEvent>(_ => popover.Hide(null), TrickleDown.TrickleDown);
            list.Scrolled += () => popover.Hide(null);
            root.RegisterCallback<DragUpdatedEvent>(_ => popover.Hide(null), TrickleDown.TrickleDown);
            root.schedule.Execute(Tick).Every(50);
            built = true;
            dirty = true;
        }

        // The panel's root the keys and commands are heard at (null: none yet).
        [NonSerialized] private VisualElement keyRoot;

        private void HookPanel(IPanel panel)
        {
            var tree = panel?.visualTree;
            if (tree == keyRoot) return;
            if (keyRoot != null)
            {
                keyRoot.UnregisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
                keyRoot.UnregisterCallback<ValidateCommandEvent>(OnValidateCommand, TrickleDown.TrickleDown);
                keyRoot.UnregisterCallback<ExecuteCommandEvent>(OnCommand, TrickleDown.TrickleDown);
            }
            keyRoot = tree;
            if (keyRoot == null) return;
            keyRoot.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            keyRoot.RegisterCallback<ValidateCommandEvent>(OnValidateCommand, TrickleDown.TrickleDown);
            keyRoot.RegisterCallback<ExecuteCommandEvent>(OnCommand, TrickleDown.TrickleDown);
        }

        private void BuildTopBar()
        {
            var bar = MixerUi.Box("mxh-topbar");
            root.Add(bar);
            searchField = new TextField { value = search };
            searchField.AddToClassList("mx-field");
            searchField.AddToClassList("mxh-search");
            searchField.tooltip = "Search by name; t:Light or c:Rigidbody by type";
            // Only the field's own text: a Label inside it (the Filter's count) sends ChangeEvent<string> too, retargeted to the field.
            searchField.RegisterValueChangedCallback(evt => { if (evt.newValue != searchField.value) return; search = evt.newValue; LeaveUnitySearch(); filter.Pattern = searchOptions.For(search); MarkDirty(); });
            searchField.RegisterCallback<KeyDownEvent>(evt => { if (evt.keyCode == KeyCode.Escape) { searchField.value = string.Empty; root.Focus(); evt.StopPropagation(); } else if (evt.keyCode == KeyCode.DownArrow) { root.Focus(); evt.StopPropagation(); } });
            var searchIcon = new VectorIcon(IconGlyph.Search); searchIcon.AddToClassList("mxh-search__icon");
            searchField.Add(searchIcon);
            // The kind filters, in a menu at the end of the search field (they took a line of their own).
            filterButton = new Button { text = string.Empty, tooltip = "Show only some kinds of objects" };
            filterButton.AddToClassList("mxh-filter");
            var filterIcon = new VectorIcon(IconGlyph.Sliders) { pickingMode = PickingMode.Ignore }; filterIcon.AddToClassList("mxh-filter__icon"); filterButton.Add(filterIcon);
            filterButton.Add(MixerUi.Text("Filter", "mxh-filter__text"));
            filterCount = MixerUi.Text("", "mxh-filter__count");
            filterButton.Add(filterCount);
            MixerUi.Press(filterButton, ShowFilterMenu);
            searchOptions = new MixerSearch(searchField, "Hierarchy", () => { SyncFilter(); RebuildNow(); }, filterButton);
            bar.Add(searchField);
            bar.Add(MixerUi.Icon(IconGlyph.Plus, "Create an empty object (under the selection)", () => CreateEmpty(true), "mxh-add"));
            SyncFilter();
        }

        private void ShowFilterMenu()
        {
            var menu = new GenericMenu();
            void Kind(string name, Func<bool> get, Action<bool> set) =>
                menu.AddItem(new GUIContent(name), get(), () => { set(!get()); SyncFilter(); RebuildNow(); });
            Kind("Meshes", () => filterMeshes, v => filterMeshes = v);
            Kind("Skinned meshes", () => filterSkinned, v => filterSkinned = v);
            Kind("Lights", () => filterLights, v => filterLights = v);
            Kind("Cameras", () => filterCameras, v => filterCameras = v);
            Kind("Prefabs", () => filterPrefabs, v => filterPrefabs = v);
            Kind("Missing", () => filterMissing, v => filterMissing = v);
            Kind("Inactive", () => filterInactive, v => filterInactive = v);
            menu.AddSeparator("");
            if (FilterCount() > 0)
                menu.AddItem(new GUIContent("Show everything"), false, () =>
                {
                    filterMeshes = filterSkinned = filterLights = filterCameras = filterPrefabs = filterMissing = filterInactive = false;
                    SyncFilter(); RebuildNow();
                });
            else menu.AddDisabledItem(new GUIContent("Show everything"));
            menu.DropDown(filterButton.worldBound);
        }

        private int FilterCount() => (filterMeshes ? 1 : 0) + (filterSkinned ? 1 : 0) + (filterLights ? 1 : 0) + (filterCameras ? 1 : 0)
                                     + (filterPrefabs ? 1 : 0) + (filterMissing ? 1 : 0) + (filterInactive ? 1 : 0);

        private void SyncFilter()
        {
            filter.Pattern = searchOptions != null ? searchOptions.For(search) : new SearchPattern(search, false, false);
            filter.Meshes = filterMeshes; filter.Skinned = filterSkinned; filter.Lights = filterLights; filter.Cameras = filterCameras;
            filter.Prefabs = filterPrefabs; filter.Missing = filterMissing; filter.Inactive = filterInactive;
            if (filterButton == null) return;
            int count = FilterCount();
            filterButton.EnableInClassList("mxh-filter--on", count > 0);
            filterCount.text = count > 0 ? count.ToString() : string.Empty;
            MixerUi.Show(filterCount, count > 0);
        }

        private void ApplyDensity()
        {
            list.SetRowHeight(Compact ? CompactRowHeight : RowHeight);
            root.EnableInClassList("mxh-root--compact", Compact);
            RefreshRows();
        }

        private void Tick()
        {
            if (!built) return;
            PersistExpanded(force: false);
            PollThumbnails();
            ReleaseUnusedPictures();
            TickHooks();
            if (!visible) return;
            // Something cut or pasted (here or in Unity's Hierarchy): the cut rows' dimmed look.
            bool cut = UnityClipboard.HasCut;
            if (cut != cutShown) { cutShown = cut; rebind = true; }
            // A component switched elsewhere (its Inspector, a script in Play mode, Undo): its icon's cross.
            if (!dirty) PollComponentStates();
            if (!dirty && model.NeedsRefresh) MarkChanged();
            if (!dirty)
            {
                // Only what the rows show changed (a light turned, a rank came, a scene saved).
                if (rebind) RefreshRows();
                return;
            }
            // Hierarchy changes come in bursts (an import, a prefab apply): one rebuild per 60 ms is plenty.
            if (EditorApplication.timeSinceStartup - lastRebuild < 0.06) return;
            RebuildNow();
        }

        // What the user did (a fold, a filter, a drop) shows at once, without waiting for the burst throttle.
        private void RebuildNow()
        {
            if (!built) return;
            dirty = false;
            lastRebuild = EditorApplication.timeSinceStartup;
            Rebuild();
        }

        // The rows listed again from the model's kept facts (only what changes made stale is read again), then bound once:
        // the binds the item count's layout makes and the refresh's are one pass (BindRow skips the second).
        private void Rebuild()
        {
            if (changed) model.RefreshAfterChange(filter); else model.Refresh(filter);
            changed = false;
            if (verify) Verify();
            int deepest = 0;
            foreach (var row in model.Rows) if (row.Depth - 1 > deepest) deepest = row.Depth - 1;
            deepestLevel = deepest;
            // Before the spans: an armature row's height depends on its indent.
            UpdateIndentStep();
            bindGeneration++;
            rebind = false;
            list.SetItemCount(model.Count, keepAtEnd: false);
            list.RefreshRows();
            ReleaseUnusedPictures();
            // An expression found too slow while matching shows on the field.
            searchOptions?.ShowState();
            UpdateFooter();
        }

        // The debugging net under the incremental model: the rows from scratch, compared.
        private void Verify()
        {
            var differences = model.Verify(filter);
            if (differences.Count > 0) Debug.LogWarning("[Mixer] The Hierarchy's kept rows differ from rows built from scratch:\n" + string.Join("\n", differences));
        }

        private void UpdateFooter()
        {
            int shown = model.ObjectCount;
            int selected = Selection.gameObjects.Length;
            footer.text = (filter.Any ? shown + " matching" : shown + (shown == 1 ? " object shown" : " objects shown")) + (selected > 0 ? " · " + selected + " selected" : "")
                          + (MixerLinkService.Connected ? " · Blender linked" : "");
        }

        /// <summary>Opens the way to an object and scrolls it on screen (tests, pings). A window whose rows are not
        /// built yet (a background tab after a reload) only opens the way.</summary>
        internal void RevealObject(GameObject go)
        {
            if (go == null) return;
            if (!built || list == null) { model.Reveal(go); return; }
            model.Reveal(go);
            RebuildNow();
            int index = model.IndexOf(go.GetInstanceID());
            if (index >= 0) list.Reveal(index);
        }

        // Only the rows' selected look changes: the rows themselves stay (a rectangle drag in the Scene view changes the
        // selection many times a second).
        private void OnSelectionChanged()
        {
            if (!built) return;
            if (selectingHere) selectingHere = false;
            else RevealRow(Selection.activeGameObject);
            RefreshSelection();
            UpdateFooter();
        }

        private void RefreshSelection()
        {
            foreach (var element in list.Rows)
            {
                if (element.resolvedStyle.display == DisplayStyle.None) continue;
                var row = RowOf(element);
                element.EnableInClassList("mxh-row--selected", row != null && !row.IsScene && Selection.Contains(row.InstanceId));
            }
        }

        // A bone sub-selected in Weight Paint (here or in the Scene view's armature overlay) shows at once.
        private void OnSubSelectionChanged()
        {
            if (!built) return;
            var bone = BoneSubSelection.Bone;
            RevealRow(bone != null ? bone.gameObject : null);
            // The sub-selected look and its badge are bound with the row.
            RefreshRows();
        }

        private void RevealRow(GameObject go)
        {
            // A prefab asset picked in the Project is in no scene: nothing here to open.
            if (go != null && !go.scene.IsValid()) go = null;
            if (go != null && model.IndexOf(go.GetInstanceID()) < 0 && !filter.Any) { model.Reveal(go); RebuildNow(); }
            int index = go != null ? model.IndexOf(go.GetInstanceID()) : -1;
            // Rows scrolled on screen are bound by the list; the selected look is the caller's (RefreshSelection).
            if (index >= 0) list.Reveal(index);
        }

        // ---- Expanded state across editor starts ---------------------------------------------------------------------

        // An editor start (no folds in this session yet): the objects open when the editor closed open again.
        private void RestoreExpanded()
        {
            if (HierarchyModel.HasSessionState || persistedExpanded == null || persistedExpanded.Count == 0) return;
            var ids = new List<GlobalObjectId>();
            foreach (string text in persistedExpanded) if (GlobalObjectId.TryParse(text, out var id)) ids.Add(id);
            if (ids.Count == 0) return;
            var instances = new int[ids.Count];
            try { GlobalObjectId.GlobalObjectIdentifiersToInstanceIDsSlow(ids.ToArray(), instances); }
            catch (Exception) { return; }
            model.Restore(instances);
        }

        // At most once a second, and when the window goes: the open objects that have a stable id (saved scenes' objects).
        private void PersistExpanded(bool force)
        {
            if (model.Version == persistedVersion) return;
            double now = EditorApplication.timeSinceStartup;
            if (!force && now - lastPersist < 1.0) return;
            lastPersist = now;
            persistedVersion = model.Version;
            var objects = new List<Object>();
            foreach (int id in model.Expanded)
            {
                if (objects.Count >= PersistedLimit) break;
                if (EditorUtility.InstanceIDToObject(id) is GameObject go && go.scene.IsValid() && !string.IsNullOrEmpty(go.scene.path)) objects.Add(go);
            }
            var ids = new GlobalObjectId[objects.Count];
            try { if (objects.Count > 0) GlobalObjectId.GetGlobalObjectIdsSlow(objects.ToArray(), ids); }
            catch (Exception) { return; }
            persistedExpanded = ids.Where(i => i.identifierType != 0).Select(i => i.ToString()).ToList();
        }

        // ---- Rows ---------------------------------------------------------------------------------------------------

        private VisualElement MakeRow()
        {
            var row = MixerUi.Box("mxh-row");
            row.Add(new MixerIndent("mxh-row__indent"));
            var chevron = MixerUi.Icon(IconGlyph.Chevron, "", null, evt =>
            {
                var r = RowOf(row);
                if (r != null && r.HasChildren)
                {
                    if (r.IsScene) model.SetSceneFolded(r.Scene, r.Expanded); else model.SetExpanded(r.InstanceId, !r.Expanded, evt.altKey);
                    RebuildNow();
                }
                evt.StopPropagation();
            }, "mxh-row__chevron");
            row.Add(chevron);
            var dot = MixerUi.Box("mxh-row__dot", PickingMode.Ignore);
            row.Add(dot);
            row.Add(MakeActiveBox(row));
            var picture = MixerUi.Box("mxh-row__picture", PickingMode.Ignore);
            row.Add(picture);
            var icon = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore }; icon.AddToClassList("mxh-row__icon"); picture.Add(icon);
            var glyph = new VectorIcon(IconGlyph.Bones); glyph.AddToClassList("mxh-row__glyph"); picture.Add(glyph);
            var thumbnail = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore }; thumbnail.AddToClassList("mxh-row__thumbnail"); picture.Add(thumbnail);
            // A VRChat avatar's picture carries VRChat's logo.
            var vrchat = VRChatLogo.Create();
            if (vrchat != null) { vrchat.AddToClassList("mxh-row__vrchat-mark"); vrchat.tooltip = "A VRChat avatar (it has an avatar descriptor)"; vrchat.pickingMode = PickingMode.Position; picture.Add(vrchat); }
            var body = MixerUi.Box("mxh-row__body", PickingMode.Ignore);
            row.Add(body);
            var line = MixerUi.Box("mxh-row__line", PickingMode.Ignore);
            body.Add(line);
            line.Add(MixerUi.Text("", "mxh-row__name"));
            var rename = new TextField(); rename.AddToClassList("mxh-row__rename"); MixerUi.Show(rename, false); line.Add(rename);
            line.Add(MixerUi.Box("mxh-row__badges", PickingMode.Ignore));
            line.Add(MixerUi.Spacer());
            var components = MixerUi.Box("mxh-row__components", PickingMode.Ignore);
            line.Add(components);
            // As Unity's Hierarchy: a click switches the object and its children, Alt+click the object alone.
            var pick = MixerUi.Icon(IconGlyph.Lock, "Pickable in the Scene view (Alt+click: this object only)", null, evt =>
            {
                var r = RowOf(row);
                if (r?.Object != null) { SceneVisibilityManager.instance.TogglePicking(r.Object, !evt.altKey); model.VisibilityChanged(); RebuildNow(); }
                evt.StopPropagation();
            }, "mxh-row__pick");
            var eye = MixerUi.Icon(IconGlyph.Eye, "Visible in the Scene view (Alt+click: this object only)", null, evt =>
            {
                var r = RowOf(row);
                if (r?.Object != null) { SceneVisibilityManager.instance.ToggleVisibility(r.Object, !evt.altKey); model.VisibilityChanged(); RebuildNow(); }
                evt.StopPropagation();
            }, "mxh-row__eye");
            // At the end of the name's line, or at the row's right end on rows with a light's ball or a drop field.
            var switches = MixerUi.Box("mxh-row__switches");
            switches.Add(pick);
            switches.Add(eye);
            line.Add(switches);
            // Other tools' decorations, first so everything on the line draws over them.
            line.Insert(0, MakeDecorations(row, components, switches));
            body.Add(MakeSecondLine(row));
            body.Add(MakeAvatarLines(row));
            // Right of the lines: a light's turning ball, My Avatar's drop field on an avatar root.
            row.Add(MakeLightSphere(row));
            row.Add(MakeDropField(row));
            row.RegisterCallback<PointerDownEvent>(evt => OnRowPointerDown(row, evt));
            // A double-click on the row's controls (the active box, the light's ball, the switches) is theirs.
            row.RegisterCallback<ClickEvent>(evt => { if (evt.clickCount == 2 && !OnControl(evt.target as VisualElement, row)) OnRowDoubleClick(row); });
            rename.RegisterCallback<FocusOutEvent>(_ => CommitRename(row, rename, true));
            rename.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) { CommitRename(row, rename, true); evt.StopPropagation(); }
                else if (evt.keyCode == KeyCode.Escape) { CommitRename(row, rename, false); evt.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            HookComponentIcons(row, RowView.Of(row));
            return row;
        }

        private HierarchyRow RowOf(VisualElement element) => model[list.ItemOf(element)];

        private static readonly string[] ControlClasses = { "mxh-row__active", "mxh-row__sphere", "mxh-row__chevron", "mxh-row__switches", "mxh-drop", "mxh-bones", "mxh-refit", "mxh-row__rename", "mxh-row__component", "mxh-row__more" };

        private static bool OnControl(VisualElement target, VisualElement row)
        {
            for (var e = target; e != null && e != row; e = e.parent)
                if (e is Button || ControlClasses.Any(e.ClassListContains)) return true;
            return false;
        }

        // Counts the passes that bind every shown row (RefreshRows): a row bound once in a pass is not bound again in it.
        [NonSerialized] private int bindGeneration;
        [NonSerialized] private int pooledRows;

        // Binds every shown row again, once.
        private void RefreshRows()
        {
            if (list == null) return;
            bindGeneration++;
            rebind = false;
            list.RefreshRows();
        }

        private void BindRow(VisualElement element, int index)
        {
            var row = model[index];
            if (row == null) return;
            var view = ViewOf(element) ?? RowView.Of(element);
            // The list binds a row when its item changes and again when every row is refreshed: once per pass is enough.
            if (view.Generation == bindGeneration && view.Index == index && ReferenceEquals(view.Row, row)) return;
            view.Generation = bindGeneration;
            view.Index = index;
            view.Row = row;
            var indent = view.Indent;
            var chevron = view.Chevron;
            var dot = view.Dot;
            var icon = view.Icon;
            var name = view.Name;
            var rename = view.Rename;
            var pick = view.Pick;
            var eye = view.Eye;
            // A guide under the fold arrow of each object above (the scene's own arrow excepted).
            indent.Set(IndentOf(row.Depth) + (row.IsScene ? 0f : 4f), row.IsScene ? 0 : Mathf.Max(0, row.Depth - 1), indentStep, 13f);
            chevron.style.visibility = row.HasChildren ? Visibility.Visible : Visibility.Hidden;
            chevron.EnableInClassList("mxh-row__chevron--open", row.Expanded);
            element.EnableInClassList("mxh-row--scene", row.IsScene);
            element.EnableInClassList("mxh-row--selected", !row.IsScene && Selection.Contains(row.InstanceId));
            var picked = BoneSubSelection.Bone;
            bool subSelected = !row.IsScene && picked != null && row.Object == picked.gameObject;
            element.EnableInClassList("mxh-row--subselected", subSelected);
            element.EnableInClassList("mxh-row--dim", !row.IsScene && (!row.Active || !row.Match));
            element.EnableInClassList("mxh-row--prefab", row.PrefabInstance);
            element.EnableInClassList("mxh-row--missing", row.PrefabMissing || row.MissingScript);
            element.EnableInClassList("mxh-row--hidden", row.Hidden);
            element.EnableInClassList("mxh-row--odd", index % 2 == 1);
            element.EnableInClassList("mxh-row--excluded", row.Excluded);
            element.EnableInClassList("mxh-row--cut", !row.IsScene && cutShown && IsCut(row.Object));
            element.EnableInClassList("mxh-row--ping", pingId != 0 && !row.IsScene && row.InstanceId == pingId);
            BindDecorations(view);
            name.text = row.IsScene ? row.Name + (row.Scene.isLoaded && row.Scene.isDirty ? " *" : "") + (row.Scene.isLoaded || row.IsDontDestroyOnLoad ? "" : " (not loaded)") : row.Name;
            name.EnableInClassList("mxh-row__name--active-scene", row.IsScene && row.Active);
            bool renaming = row.Object != null && row.InstanceId == renamingId;
            MixerUi.Show(name, !renaming);
            MixerUi.Show(rename, renaming);
            rename.userData = renaming ? (object)row.InstanceId : null;
            bool tall = Tall(row);
            element.EnableInClassList("mxh-row--tall", tall);
            BindRich(view, element, row, tall);
            if (row.IsScene)
            {
                HideBadges(view);
                icon.image = EditorGUIUtility.IconContent("SceneAsset Icon").image;
                MixerUi.Show(dot, false); MixerUi.Show(pick, false); MixerUi.Show(eye, false);
                return;
            }
            // Unity's own icon of the object: a prefab, a model, a variant or a missing prefab as its Hierarchy shows them.
            icon.image = IconOf(row);
            if (view.Logo != null) MixerUi.Show(view.Logo, row.VrchatAvatar && !element.ClassListContains("mxh-row--picture"));
            MixerUi.Show(view.PrefabBadge, row.PrefabRoot);
            if (row.PrefabRoot) view.PrefabBadge.tooltip = row.PrefabMissing ? "The prefab asset is missing" : "A prefab instance";
            MixerUi.Show(view.MissingBadge, row.MissingScript);
            bool painting = subSelected && PaintsPicked();
            MixerUi.Show(view.PaintingBadge, subSelected && painting);
            MixerUi.Show(view.PosingBadge, subSelected && !painting);
            BindComponents(view, row);
            MixerUi.Show(dot, ShowDots);
            dot.EnableInClassList("mxh-row__dot--excluded", row.Excluded);
            dot.EnableInClassList("mxh-row__dot--linked", !row.Excluded && MixerLinkService.Connected);
            dot.EnableInClassList("mxh-row__dot--owned", row.BlenderOwned);
            dot.tooltip = row.BlenderOwned ? "Being edited in Blender" : row.Excluded ? "Kept out of Blender" : MixerLinkService.Connected ? "In the Blender project" : "Goes to Blender when it is linked";
            MixerUi.Show(pick, true); MixerUi.Show(eye, true);
            pick.EnableInClassList("mxh-row__switch--off", row.PickingDisabled);
            eye.EnableInClassList("mxh-row__switch--off", row.Hidden);
            if (view.PickIcon != null) view.PickIcon.Glyph = row.PickingDisabled ? IconGlyph.Lock : IconGlyph.Unlock;
            if (view.EyeIcon != null) view.EyeIcon.Glyph = row.Hidden ? IconGlyph.EyeOff : IconGlyph.Eye;
            if (renaming && (renameFocus || rename.value != row.Name && !rename.focusController?.focusedElement?.Equals(rename.Q(TextField.textInputUssName)) == true))
            {
                renameFocus = false;
                rename.SetValueWithoutNotify(row.Name);
                rename.schedule.Execute(() => { rename.Q(TextField.textInputUssName)?.Focus(); rename.SelectAll(); }).StartingIn(10);
            }
        }

        // ---- Indent -------------------------------------------------------------------------------------------------

        /// <summary>
        /// The step per level for a list <paramref name="width"/> points wide whose deepest row is <paramref name="levels"/>
        /// levels in: <see cref="IndentStep"/> while those levels take at most <see cref="IndentShare"/> of the width and
        /// leave that row <see cref="NameRoom"/> points for its name, else the step that does both, in half points, never
        /// under <see cref="MinIndentStep"/>.
        /// </summary>
        internal static float StepFor(float width, int levels)
        {
            if (levels <= 0 || float.IsNaN(width) || width <= 0f) return IndentStep;
            float share = width * IndentShare / levels;
            float name = (width - RowParts - NameRoom) / levels;
            float step = Mathf.Floor(Mathf.Min(share, name) * 2f) / 2f;
            return Mathf.Clamp(step, MinIndentStep, IndentStep);
        }

        /// <summary>Where a row at <paramref name="depth"/> starts (whole points, so its text stays sharp).</summary>
        private float IndentOf(int depth) => Mathf.Round(Mathf.Max(0, depth - 1) * indentStep);

        /// <summary>The step the rows are bound with (tests).</summary>
        internal float CurrentIndentStep => indentStep;

        // The step for the list's width (its scroll bar included, so the bar coming and going changes nothing) and the
        // deepest row listed (not only those on screen: scrolling keeps the step). True when it changed.
        private bool UpdateIndentStep()
        {
            float step = StepFor(list != null ? list.layout.width : float.NaN, deepestLevel);
            if (Mathf.Approximately(step, indentStep)) return false;
            indentStep = step;
            return true;
        }

        private static void HideBadges(RowView view)
        {
            if (view.Logo != null) MixerUi.Show(view.Logo, false);
            MixerUi.Show(view.PrefabBadge, false);
            MixerUi.Show(view.MissingBadge, false);
            MixerUi.Show(view.PaintingBadge, false);
            MixerUi.Show(view.PosingBadge, false);
            for (int i = 0; i < RowView.ComponentIcons; i++) { MixerUi.Show(view.ComponentIcon[i], false); view.ComponentOf[i] = null; }
            MixerUi.Show(view.More, false);
            view.Hidden.Clear();
            view.ComponentsShown = 0;
        }

        // Whether the sub-selected bone is the painted channel (else it is only posed).

        private static bool PaintsPicked()
        {
            var target = MixerSceneTool.FocusTarget ?? MixerSession.First;
            var skinned = target?.Skinned;
            var channel = MixerSceneTool.ChannelOn(target);
            return skinned != null && !channel.IsGroup && channel.Bone >= 0 && channel.Bone < skinned.bones.Length && skinned.bones[channel.Bone] == BoneSubSelection.Bone;
        }

        private static VisualElement Badge(string text, string tooltip, string cls)
        {
            var badge = MixerUi.Text(text, "mxh-badge");
            badge.AddToClassList(cls);
            badge.tooltip = tooltip;
            return badge;
        }

        // ---- Selection, keys, rename ---------------------------------------------------------------------------------

        private void OnRowPointerDown(VisualElement element, PointerDownEvent evt)
        {
            var row = RowOf(element);
            if (row == null) return;
            root.Focus();
            int index = list.ItemOf(element);
            if (row.IsScene)
            {
                if (evt.button == 0 && evt.clickCount == 2 && row.Scene.isLoaded && !row.IsDontDestroyOnLoad && !IsPrefabStageScene(row.Scene)) SceneManager.SetActiveScene(row.Scene);
                return;
            }
            if (evt.button == 1)
            {
                if (!Selection.Contains(row.InstanceId)) Select(index, false, false);
                else cursorId = row.InstanceId;
                return;
            }
            if (evt.button != 0) return;
            // Weight Paint: a plain click on a bone of the painted rig sub-selects it and the mesh stays selected (Shift
            // and Ctrl clicks still select in Unity). Nothing to drag then: a drag would move the selected mesh.
            bool plain = !evt.shiftKey && !evt.ctrlKey && !evt.commandKey;
            if (plain && row.Object != null && BoneSubSelection.Pick(row.Object.transform)) { RefreshRows(); return; }
            if (row.Object == null) return;
            // As Unity's Hierarchy: the press selects nothing yet. A release over the same row selects (ReleasePress); a
            // drag carries the row, or the selection it is part of, and leaves the selection (and the Inspector) as it is.
            press = new PendingPress { Id = row.InstanceId, Shift = evt.shiftKey && AnchorIndex() >= 0, Action = evt.ctrlKey || evt.commandKey };
            BeginDrag(index, evt);
        }

        // A press on a row waiting for its release (a click) or a drag.
        private struct PendingPress
        {
            public int Id;
            public bool Shift, Action;
        }
        [NonSerialized] private PendingPress press;

        /// <summary>The row a press waits on (0: none; tests).</summary>
        internal int PressedId => press.Id;

        // The release of a press on a row: over the same row, without a drag, it selects as a click does.
        private void ReleasePress(Vector2 worldPosition)
        {
            var pressed = press;
            press = default;
            if (pressed.Id == 0) return;
            int index = list.ItemAt(list.WorldToLocal(worldPosition));
            if (index < 0 || model[index] == null || model[index].IsScene || model[index].InstanceId != pressed.Id) return;
            BoneSubSelection.Clear();
            Select(index, pressed.Shift, pressed.Action && !pressed.Shift);
        }

        // The objects a drag from the pressed row carries (HierarchyPress.Dragged).
        private Object[] DraggedObjects(HierarchyRow row)
        {
            if (row?.Object == null) return Array.Empty<Object>();
            var selected = Selection.gameObjects.Where(g => g != null && g.scene.IsValid()).Select(g => g.GetInstanceID()).ToList();
            var ids = HierarchyPress.Dragged(row.InstanceId, selected, press.Shift ? RangeTo(model.IndexOf(row.InstanceId)) : null, press.Shift, press.Action && !press.Shift);
            var objects = new List<Object>();
            foreach (int id in ids)
                if (EditorUtility.InstanceIDToObject(id) is GameObject go && go != null && go.scene.IsValid()) objects.Add(go);
            return objects.ToArray();
        }

        // The rows from the anchor to index (a Shift+click's range), or null without an anchor.
        private List<int> RangeTo(int index)
        {
            int anchor = AnchorIndex();
            if (anchor < 0 || index < 0) return null;
            int from = Mathf.Min(anchor, index), to = Mathf.Max(anchor, index);
            var ids = new List<int>();
            for (int i = from; i <= to; i++) if (model[i]?.Object != null) ids.Add(model[i].InstanceId);
            return ids;
        }

        private void OnRowDoubleClick(VisualElement element)
        {
            var row = RowOf(element);
            if (row?.Object == null) return;
            var picked = BoneSubSelection.Bone;
            if (picked != null && row.Object == picked.gameObject) { BoneSubSelection.Frame(); return; }
            Selection.activeGameObject = row.Object;
            SceneView.FrameLastActiveSceneView();
        }

        // The row a Shift+click extends from, found again after every rebuild (rows move when folds change).
        private int AnchorIndex() => anchorId != 0 ? model.IndexOf(anchorId) : -1;

        private void Select(int index, bool range, bool toggle)
        {
            var row = model[index];
            if (row?.Object == null) return;
            var before = Selection.instanceIDs;
            if (range)
            {
                Selection.instanceIDs = (RangeTo(index) ?? new List<int> { row.InstanceId }).ToArray();
            }
            else if (toggle)
            {
                var ids = Selection.instanceIDs.ToList();
                if (ids.Contains(row.InstanceId)) ids.Remove(row.InstanceId); else ids.Add(row.InstanceId);
                Selection.instanceIDs = ids.ToArray();
                anchorId = row.InstanceId;
            }
            else
            {
                // The row alone (setting only the active object keeps a selection it is already part of).
                Selection.instanceIDs = new[] { row.InstanceId };
                Selection.activeInstanceID = row.InstanceId;
                anchorId = row.InstanceId;
            }
            cursorId = row.InstanceId;
            if (!Selection.instanceIDs.SequenceEqual(before)) selectingHere = true;
            RefreshSelection();
        }

        // The row the keys step from: the cursor while it is selected, else Unity's active object.
        private int CursorIndex()
        {
            int index = cursorId != 0 && Selection.Contains(cursorId) ? model.IndexOf(cursorId) : -1;
            if (index >= 0) return index;
            return Selection.activeGameObject != null ? model.IndexOf(Selection.activeGameObject.GetInstanceID()) : -1;
        }

        // A rename whose row is not shown (a search hides the new object) is given up: it would hold every key.
        private bool Renaming
        {
            get
            {
                if (renamingId != 0 && model.IndexOf(renamingId) < 0) renamingId = 0;
                return renamingId != 0;
            }
        }

        private void OnKey(KeyDownEvent evt)
        {
            if (Renaming) return;
            if (InTextField(evt)) return;
            // The light's ball turns with the arrows while it has the focus.
            if (evt.target is OrbitSphere) return;
            int current = CursorIndex();
            bool command = evt.ctrlKey || evt.commandKey;
            switch (evt.keyCode)
            {
                case KeyCode.DownArrow: Step(current, 1, evt.shiftKey); evt.StopPropagation(); break;
                case KeyCode.UpArrow: Step(current, -1, evt.shiftKey); evt.StopPropagation(); break;
                case KeyCode.Home: Step(-1, 1, evt.shiftKey); evt.StopPropagation(); break;
                case KeyCode.End: Step(model.Count, -1, evt.shiftKey); evt.StopPropagation(); break;
                // A page of rows, as Unity's Hierarchy: to the last (first) row on screen, then a screen further.
                case KeyCode.PageDown: StepPage(current, 1, evt.shiftKey); evt.StopPropagation(); break;
                case KeyCode.PageUp: StepPage(current, -1, evt.shiftKey); evt.StopPropagation(); break;
                case KeyCode.RightArrow: if (current >= 0 && model[current].HasChildren) { if (!model[current].Expanded) model.SetExpanded(model[current].InstanceId, true, evt.altKey); else Step(current, 1, false); RebuildNow(); } evt.StopPropagation(); break;
                case KeyCode.LeftArrow:
                    if (current >= 0) { if (model[current].Expanded && model[current].HasChildren) model.SetExpanded(model[current].InstanceId, false, evt.altKey); else { var parent = model[current].Object.transform.parent; if (parent != null) Selection.activeGameObject = parent.gameObject; } RebuildNow(); }
                    evt.StopPropagation(); break;
                // F2 normally comes as Unity's Edit › Rename command (OnCommand); the key itself when nothing took it.
                case KeyCode.F2: BeginRename(); evt.StopPropagation(); break;
                case KeyCode.Return: case KeyCode.KeypadEnter: if (evt.target is Button) break; BeginRename(); evt.StopPropagation(); break;
                // As Unity: Delete, or Cmd+Backspace on macOS; a plain Backspace deletes nothing.
                case KeyCode.Delete: DeleteSelection(); evt.StopPropagation(); break;
                case KeyCode.Backspace: if (evt.commandKey) { DeleteSelection(); evt.StopPropagation(); } break;
                case KeyCode.F: if (!evt.ctrlKey) { Frame(evt.shiftKey); evt.StopPropagation(); } else { FocusSearch(); evt.StopPropagation(); } break;
                case KeyCode.D: if (command) { Duplicate(); evt.StopPropagation(); } break;
                case KeyCode.A: if (command) { SelectAll(); evt.StopPropagation(); } break;
                case KeyCode.Escape: ForgetCut(); Selection.activeObject = null; RefreshRows(); evt.StopPropagation(); break;
            }
        }

        /// <summary>
        /// The Edit menu's commands the hierarchy answers while it has the focus, as Unity's Hierarchy does. Unity's Shortcut
        /// Manager turns their keys (F2, Ctrl+C, Ctrl+X, Ctrl+V, Ctrl+Shift+V, Ctrl+D, Delete, Ctrl+A, F, Shift+F, Ctrl+F, or
        /// whatever the user bound them to) into these commands for the focused window, which then never sees the key.
        /// </summary>
        internal static readonly HashSet<string> Commands = new HashSet<string>
        {
            "Find", "Rename", "Duplicate", "Delete", "SoftDelete", "SelectAll", "DeselectAll", "InvertSelection", "SelectChildren",
            "SelectPrefabRoot", "Copy", "Cut", "Paste", "PasteAsChild", "FrameSelected", "FrameSelectedWithLock",
        };

        // The search field and a rename keep their own text commands (Ctrl+C copies text there, not objects).
        private bool InTextField(EventBase evt) =>
            Renaming || (evt.target is VisualElement target && (target == searchField || searchField.Contains(target) || target is TextField || target.GetFirstAncestorOfType<TextField>() != null));

        private void OnValidateCommand(ValidateCommandEvent evt)
        {
            if (!Commands.Contains(evt.commandName) || InTextField(evt)) return;
            // Paste as Child needs one object to go under and something to paste (Unity greys the menu item otherwise).
            if (evt.commandName == "PasteAsChild" && !UnityClipboard.CanPasteAsChild()) return;
            evt.StopPropagation();
        }

        private void OnCommand(ExecuteCommandEvent evt)
        {
            if (InTextField(evt) || !RunCommand(evt.commandName)) return;
            evt.StopPropagation();
        }

        /// <summary>Runs one of <see cref="Commands"/> as the hierarchy answers it; false when it is not one (tests).</summary>
        internal bool RunCommand(string name)
        {
            switch (name)
            {
                case "Find": FocusSearch(); break;
                case "Rename": BeginRename(); break;
                case "Duplicate": Duplicate(); break;
                case "Delete": case "SoftDelete": DeleteSelection(); break;
                case "Copy": Copy(); break;
                case "Cut": Cut(); break;
                case "Paste": Paste(); break;
                case "PasteAsChild": PasteAsChild(); break;
                case "SelectAll": SelectAll(); break;
                case "DeselectAll": Selection.objects = Array.Empty<Object>(); RefreshRows(); break;
                case "InvertSelection": InvertSelection(); break;
                case "SelectChildren": SelectChildren(); break;
                case "SelectPrefabRoot": SelectPrefabRoots(); break;
                case "FrameSelected": Frame(false); break;
                case "FrameSelectedWithLock": Frame(true); break;
                default: return false;
            }
            return true;
        }

        private void FocusSearch() => searchField.Q(TextField.textInputUssName)?.Focus();

        // F frames the selection in the Scene view (a bone sub-selected in Weight Paint: the bone); Shift+F also keeps the
        // view following it, as Unity's Hierarchy.
        private void Frame(bool lockView)
        {
            if (!lockView && BoneSubSelection.Bone != null) { BoneSubSelection.Frame(); return; }
            var view = SceneView.lastActiveSceneView;
            if (view != null) view.FrameSelected(lockView);
            else SceneView.FrameLastActiveSceneView();
        }

        // Every object row listed (folded branches' objects are not rows), as Unity's Hierarchy selects every visible item.
        private void SelectAll()
        {
            Selection.instanceIDs = model.Rows.Where(r => r.Object != null).Select(r => r.InstanceId).ToArray();
            RefreshRows();
        }

        // The listed object rows that are not selected; what is selected elsewhere (an asset) is let go, as Unity does.
        private void InvertSelection()
        {
            Selection.instanceIDs = model.Rows.Where(r => r.Object != null && !Selection.Contains(r.InstanceId)).Select(r => r.InstanceId).ToArray();
            RefreshRows();
        }

        // The selected objects and everything under them (Edit › Select Children).
        private void SelectChildren()
        {
            var ids = new List<int>();
            foreach (var go in Selection.gameObjects.Where(g => g != null && g.scene.IsValid()))
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                    if (!ids.Contains(t.gameObject.GetInstanceID())) ids.Add(t.gameObject.GetInstanceID());
            if (ids.Count == 0) return;
            Selection.instanceIDs = ids.ToArray();
            RefreshRows();
        }

        // The root of each selected object's outermost prefab instance (Edit › Select Prefab Root); others stay selected.
        private void SelectPrefabRoots()
        {
            var ids = new List<int>();
            foreach (var go in Selection.gameObjects.Where(g => g != null))
            {
                var root = PrefabUtility.IsPartOfPrefabInstance(go) ? PrefabUtility.GetOutermostPrefabInstanceRoot(go) : go;
                if (root != null && !ids.Contains(root.GetInstanceID())) ids.Add(root.GetInstanceID());
            }
            if (ids.Count == 0) return;
            Selection.instanceIDs = ids.ToArray();
            RefreshRows();
        }

        private void StepPage(int from, int direction, bool extend)
        {
            int page = Mathf.Max(1, (int)Math.Floor(list.VisibleRows) - 1);
            int index = from < 0 ? (direction > 0 ? -1 : model.Count) : from;
            int target = Mathf.Clamp(index + direction * page, 0, model.Count - 1);
            // Rows with a picture take several lines: a page counts rows, the list scrolls to the one reached.
            while (target >= 0 && target < model.Count && model[target].Object == null) target += direction;
            if (target < 0 || target >= model.Count) { Step(direction > 0 ? model.Count : -1, -direction, extend); return; }
            Step(target - direction, direction, extend);
        }

        private void Step(int from, int direction, bool extend)
        {
            int index = from + direction;
            while (index >= 0 && index < model.Count && model[index].Object == null) index += direction;
            if (index < 0 || index >= model.Count) return;
            if (extend && AnchorIndex() >= 0) Select(index, true, false); else { Select(index, false, false); }
            list.Reveal(index);
        }

        // The clicked row's object from a context menu, else the cursor's.
        private void BeginRename(GameObject go = null)
        {
            if (go == null) { int index = CursorIndex(); go = index >= 0 ? model[index].Object : Selection.activeGameObject; }
            if (go == null || !go.scene.IsValid()) return;
            // A selected object inside a folded branch is opened to and scrolled on screen first, as Unity's Hierarchy does.
            if (model.IndexOf(go.GetInstanceID()) < 0 && !filter.Any) { model.Reveal(go); RebuildNow(); }
            int shown = model.IndexOf(go.GetInstanceID());
            if (shown < 0) return;
            list.Reveal(shown);
            renamingId = go.GetInstanceID();
            renameFocus = true;
            RefreshRows();
        }

        private void CommitRename(VisualElement rowElement, TextField field, bool apply)
        {
            if (renamingId == 0) return;
            // A pooled row that scrolled away from the object being renamed holds no name for it: nothing is applied.
            bool ours = field.userData is int id && id == renamingId;
            var go = EditorUtility.InstanceIDToObject(renamingId) as GameObject;
            renamingId = 0;
            field.userData = null;
            if (apply && ours && go != null && !string.IsNullOrWhiteSpace(field.value) && field.value.Trim() != go.name)
            {
                var captured = AnimationRepath.Capture(new[] { go });
                Undo.RecordObject(go, "Rename " + go.name);
                go.name = field.value.Trim();
                EditorUtility.SetDirty(go);
                AskRepath(captured);
            }
            MarkEdited();
            root.Focus();
        }

        /// <summary>
        /// Deletes the selected objects as Unity's Hierarchy does (<see cref="Unsupported.DeleteGameObjectSelection"/>: one
        /// Undo step, children with their parent, Unity's own answers for prefab instances' children and Prefab Mode's root).
        /// </summary>
        internal void DeleteSelection()
        {
            var objects = Selection.gameObjects.Where(g => g != null && g.scene.IsValid()).ToList();
            if (objects.Count == 0) return;
            objects = objects.Where(g => !objects.Any(o => o != g && g.transform.IsChildOf(o.transform))).ToList();
            string what = objects.Count == 1 ? objects[0].name : objects.Count + " objects";
            Unsupported.DeleteGameObjectSelection();
            int gone = objects.Count(g => g == null);
            if (gone > 0) toasts.Show("Deleted " + (gone == objects.Count ? what : gone + " of " + objects.Count + " objects"));
            RebuildAfterEdit();
        }

        // Copy, Cut, Paste, Paste as Child and Duplicate are Unity's Hierarchy's own (UnityClipboard): the same pasteboard
        // and cut as Unity's Hierarchy, its prefab rules and Undo steps.
        internal void Duplicate()
        {
            if (!Selection.gameObjects.Any(g => g != null && g.scene.IsValid())) return;
            UnityClipboard.Duplicate();
            MarkEdited();
        }

        internal void Copy()
        {
            if (!Selection.gameObjects.Any(g => g != null && g.scene.IsValid())) return;
            UnityClipboard.Copy();
            RefreshRows();
        }

        /// <summary>
        /// Cut keeps the objects where they are, dimmed, until a Paste (here or in Unity's Hierarchy) moves them: a move keeps
        /// every reference to them (bones, PhysBones, constraints, other tools' fields), where a copy would break those.
        /// </summary>
        internal void Cut()
        {
            var objects = Selection.gameObjects.Where(g => g != null && g.scene.IsValid() && !IsStageRoot(g)).ToList();
            if (objects.Count == 0) return;
            UnityClipboard.Cut();
            if (UnityClipboard.HasCut) toasts.Show("Cut " + (objects.Count == 1 ? objects[0].name : objects.Count + " objects") + ": Paste moves " + (objects.Count == 1 ? "it" : "them") + ".");
            cutShown = UnityClipboard.HasCut;
            RefreshRows();
        }

        /// <summary>Moves what was cut beside the selected object, else pastes the copied objects there (Unity's Paste).</summary>
        internal void Paste()
        {
            UnityClipboard.Paste();
            MarkEdited();
        }

        /// <summary>
        /// Paste as Child: under <paramref name="parent"/> (a context menu's row; else the selected object), as Unity's Paste
        /// as Child does for the selected object.
        /// </summary>
        internal void PasteAsChild(GameObject parent = null)
        {
            if (parent != null && Selection.activeGameObject != parent) Selection.activeGameObject = parent;
            if (!UnityClipboard.CanPasteAsChild()) return;
            UnityClipboard.PasteAsChild();
            if (parent != null) model.SetExpanded(parent.GetInstanceID(), true);
            MarkEdited();
        }

        // Whether a row shows as cut (Unity's cut, whichever Hierarchy made it).
        private static bool IsCut(GameObject go) => UnityClipboard.IsCut(go);

        internal static bool HasCut => UnityClipboard.HasCut;

        // Whether the rows were last bound with something cut: a cut or paste in Unity's Hierarchy changes it too.
        [NonSerialized] private bool cutShown;

        private void ForgetCut()
        {
            if (!UnityClipboard.HasCut) return;
            UnityClipboard.ForgetCut();
            cutShown = false;
            RefreshRows();
        }

        // ---- New objects from Unity's GameObject menu ----------------------------------------------------------------

        // Unity's "rename new objects" setting (on by default), which its Hierarchy reads when the GameObject menu made one.
        private static readonly System.Reflection.FieldInfo RenameNewObjectsField = typeof(EditorWindow).Assembly
            .GetType("UnityEditor.SceneHierarchyWindow")?.GetField("s_EnterRenameModeForNewGO", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

        /// <summary>Whether Unity's Hierarchy would rename an object its GameObject menu just made (Unity's setting).</summary>
        internal static bool RenamesNewObjects =>
            RenameNewObjectsField?.GetValue(null) is object saved && saved.GetType().GetProperty("value")?.GetValue(saved) is bool on && on;

        // The Mixer Hierarchy the user was last in: the one a new object's rename opens in, as Unity's last used Hierarchy.
        private static MixerHierarchyWindow lastFocused;
        private void OnFocus()
        {
            lastFocused = this;
            // Unity's menu commands (Ctrl+C, Ctrl+V, Ctrl+D... as the Shortcut Manager sends them) reach a UIToolkit window only
            // through an element that has the focus: with nothing focused inside (a window just opened, or focused from its
            // tab) they would be lost. Also once Unity has given back the element focused before, if any.
            HoldKeyboard();
            root?.schedule.Execute(HoldKeyboard);
        }

        private void HoldKeyboard()
        {
            if (root?.panel == null || focusedWindow != this) return;
            if (root.panel.focusController.focusedElement == null) root.Focus();
        }

        /// <summary>
        /// Unity's GameObject menu (Create Empty, Ctrl+Shift+N, Alt+Shift+N, a light, a cube...) asks the last used Hierarchy
        /// to show the object it made and, with Unity's setting on, to rename it at once. With this window in the place of
        /// Unity's Hierarchy that request reaches no window, so it is answered here: one new object, selected, under the Undo
        /// step Unity's menu gives it ("Create " and its name), and no Unity Hierarchy open to take it.
        /// </summary>
        private void OnObjectsCreated(ref ObjectChangeEventStream stream)
        {
            int created = 0, id = 0;
            for (int i = 0; i < stream.length && created < 2; i++)
            {
                if (stream.GetEventType(i) != ObjectChangeKind.CreateGameObjectHierarchy) continue;
                stream.GetCreateGameObjectHierarchyEvent(i, out var data);
                id = data.instanceId;
                created++;
            }
            if (created != 1 || !built || renamingId != 0 || !RenamesNewObjects) return;
            if (lastFocused != null && lastFocused != this) return;
            var go = EditorUtility.InstanceIDToObject(id) as GameObject;
            if (go == null || Selection.activeGameObject != go || Undo.GetCurrentGroupName() != "Create " + go.name) return;
            if (UnityHierarchyOpen()) return;
            // The object's own change events reach the rows a moment later: they are read again now, so its row is there.
            model.Reveal(go);
            RebuildAfterEdit();
            BeginRename(go);
        }

        private static readonly Type UnityHierarchyType = typeof(EditorWindow).Assembly.GetType("UnityEditor.SceneHierarchyWindow");

        // A Unity Hierarchy the user opened (Mixer's hidden stand-in is no window): it renames Unity's new objects itself.
        internal static bool UnityHierarchyOpen() => UnityHierarchyType != null && Resources.FindObjectsOfTypeAll(UnityHierarchyType).Any(w => w != null && !UnityWindowHooks.IsListener(w));

        private void CreateEmpty(bool asChild, GameObject clicked = null)
        {
            var parent = clicked != null ? clicked : SceneParent();
            var go = new GameObject("GameObject");
            Undo.RegisterCreatedObjectUndo(go, "Create Empty");
            Place(go, parent != null ? (asChild ? parent.transform : parent.transform.parent) : null, parent != null ? parent.scene : default);
            if (parent != null && asChild) model.SetExpanded(parent.GetInstanceID(), true);
            Selection.activeGameObject = go;
            renamingId = go.GetInstanceID();
            RebuildAfterEdit();
        }

        /// <summary>
        /// Puts an object just created (and registered for Undo) under <paramref name="parent"/>, at its origin; without
        /// one, at the root of <paramref name="scene"/> (else the active scene), or in Prefab Mode under the prefab's root
        /// (a second root would be dropped when the prefab saves).
        /// </summary>
        internal static void Place(GameObject go, Transform parent, Scene scene = default)
        {
            // An asset's transform (a prefab picked in the Project) is no parent for a scene object.
            if (parent != null && !parent.gameObject.scene.IsValid()) parent = null;
            if (parent != null)
            {
                if (go.transform.parent == null && go.scene != parent.gameObject.scene) SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
                // Through Undo, so a redo of the creation puts it back under its parent.
                Undo.SetTransformParent(go.transform, parent, false, "Create " + go.name);
                return;
            }
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null)
            {
                StageUtility.PlaceGameObjectInCurrentStage(go);
                Undo.SetTransformParent(go.transform, stage.prefabContentsRoot.transform, false, "Create " + go.name);
                return;
            }
            var into = scene.IsValid() && scene.isLoaded ? scene : SceneManager.GetActiveScene();
            if (into.IsValid() && into.isLoaded && go.scene != into) SceneManager.MoveGameObjectToScene(go, into);
        }

        // Unity's active object, when it is in a scene (a prefab asset picked in the Project is not a parent here).
        private static GameObject SceneParent()
        {
            var go = Selection.activeGameObject;
            return go != null && go.scene.IsValid() ? go : null;
        }

        private static bool IsPrefabStageScene(Scene scene)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && stage.scene == scene;
        }

        private static bool IsStageRoot(GameObject go)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && stage.prefabContentsRoot == go;
        }
    }
}
