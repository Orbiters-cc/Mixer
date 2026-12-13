using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Orbiters.Mixer.Editor
{
    // Dragging rows (to reparent and reorder here, or into another window: an Inspector field, the Project, the
    // Animator), dropping prefabs and scene objects from elsewhere, and the context menus.
    internal sealed partial class MixerHierarchyWindow
    {
        internal enum DropZone { None, Above, Onto, Below }

        private int dragFrom = -1;
        private Vector2 dragStart;
        private int dropRow = -1;
        private DropZone dropZone;

        /// <summary>
        /// Asks to save a scene with changes before it is closed (Save, Don't Save or Cancel, as Unity does); false
        /// cancels. Tests replace it.
        /// </summary>
        /// <summary>Opens a scene beside the others (tests replace it to make one fail).</summary>
        internal static Func<string, OpenSceneMode, Scene> OpenSceneAdditive = EditorSceneManager.OpenScene;

        internal static Func<Scene, bool> AskToSaveScene = scene => EditorSceneManager.SaveModifiedScenesIfUserWantsTo(new[] { scene });

        private void BeginDrag(int index, PointerDownEvent evt)
        {
            dragFrom = index;
            dragStart = evt.position;
        }

        private void OnViewportPointerDown(PointerDownEvent evt)
        {
            if (evt.button == 0 && list.ItemAt(list.WorldToLocal(evt.position)) < 0) { Selection.activeObject = null; RefreshRows(); root.Focus(); }
        }

        private void OnViewportPointerMove(PointerMoveEvent evt)
        {
            if (dragFrom < 0) return;
            // A release outside the window never came back as a pointer up: a move without the button held is no drag.
            if ((evt.pressedButtons & 1) == 0) { press = default; EndDrag(); return; }
            if (((Vector2)evt.position - dragStart).magnitude < 5f) return;
            StartDrag();
        }

        private void OnViewportPointerUp(PointerUpEvent evt)
        {
            if (evt.button == 0 && dragFrom >= 0) ReleasePress(evt.position);
            else press = default;
            EndDrag();
        }

        /// <summary>
        /// Starts Unity's drag and drop of scene objects (tests replace it: a drag only starts from a real mouse event).
        /// </summary>
        internal static Action<Object[], string> StartUnityDrag = (objects, title) =>
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = objects;
            DragAndDrop.paths = Array.Empty<string>();
            DragAndDrop.StartDrag(title);
        };

        // Unity's own drag and drop, as its Hierarchy does: the rows land in Inspector fields (a PhysBone's root, a
        // constraint's source), the Project (a prefab), the Animator, Unity's Hierarchy and back here (a move).
        // The selection stays as it is (the Inspector keeps its object): the drag carries the pressed row, or the selection
        // it is part of (HierarchyPress.Dragged).
        private void StartDrag()
        {
            var row = model[dragFrom];
            dragFrom = -1;
            // The row under the press may have changed since (a rebuild): only the pressed object is dragged.
            if (row == null || row.InstanceId != press.Id) row = press.Id != 0 ? model[model.IndexOf(press.Id)] : null;
            var objects = DraggedObjects(row);
            press = default;
            if (objects.Length == 0) return;
            StartUnityDrag(objects, objects.Length == 1 ? objects[0].name : "<Multiple>");
        }

        private void EndDrag()
        {
            StopEdgeScroll();
            dragFrom = -1;
            dropRow = -1;
            dropZone = DropZone.None;
            if (dragLine != null) MixerUi.Show(dragLine, false);
        }

        private void UpdateDrop(Vector2 worldPosition)
        {
            var local = list.WorldToLocal(worldPosition);
            int index = list.ItemAt(local);
            dropRow = -1; dropZone = DropZone.None;
            MixerUi.Show(dragLine, false);
            if (index < 0) return;
            var row = model[index];
            float rowTop = list.TopOf(index);
            float within = list.ChangeCoordinatesTo(list.Viewport, local).y - rowTop;
            float h = list.HeightOf(index);
            if (row.IsScene || IsStageRoot(row.Object)) dropZone = DropZone.Onto;
            else if (within < h * 0.25f) dropZone = DropZone.Above;
            else if (within > h * 0.75f) dropZone = DropZone.Below;
            else dropZone = DropZone.Onto;
            dropRow = index;
            MixerUi.Show(dragLine, true);
            dragLine.EnableInClassList("mxh-dragline--onto", dropZone == DropZone.Onto);
            float indent = IndentOf(row.Depth) + 24f;
            dragLine.style.left = dropZone == DropZone.Onto ? 2f : indent;
            dragLine.style.top = dropZone == DropZone.Above ? rowTop : dropZone == DropZone.Below ? rowTop + h - 2f : rowTop;
            dragLine.style.height = dropZone == DropZone.Onto ? h : 2f;
        }

        private static List<GameObject> DraggedSceneObjects() =>
            DragAndDrop.objectReferences.OfType<GameObject>().Where(g => g != null && g.scene.IsValid()).ToList();

        private static List<GameObject> DraggedPrefabs() =>
            DragAndDrop.objectReferences.OfType<GameObject>().Where(g => g != null && !g.scene.IsValid() && EditorUtility.IsPersistent(g)).ToList();

        // Scene assets, when they are all the drag holds (as Unity's Hierarchy takes them).
        private static List<SceneAsset> DraggedScenes()
        {
            var references = DragAndDrop.objectReferences;
            if (references == null || references.Length == 0 || references.Any(o => !(o is SceneAsset))) return new List<SceneAsset>();
            return references.Cast<SceneAsset>().ToList();
        }

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            if (DragOver(evt.mousePosition)) evt.StopPropagation();
        }

        // The drop line and Unity's cursor for what is dragged over a point of the window. False when it is nothing this
        // list takes.
        private bool DragOver(Vector2 worldPosition)
        {
            if (DraggedScenes().Count > 0)
            {
                bool refused = ScenesRefused() != null;
                if (refused) { dropRow = -1; dropZone = DropZone.None; MixerUi.Show(dragLine, false); }
                else UpdateSceneDrop(worldPosition);
                DragAndDrop.visualMode = refused ? DragAndDropVisualMode.Rejected : DragAndDropVisualMode.Copy;
                return true;
            }
            var moving = DraggedSceneObjects();
            var prefabs = DraggedPrefabs();
            if (moving.Count == 0 && prefabs.Count == 0) return false;
            UpdateDrop(worldPosition);
            if (moving.Count > 0) DragAndDrop.visualMode = dropRow >= 0 ? DragAndDropVisualMode.Move : DragAndDropVisualMode.Rejected;
            else DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            return true;
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            var scenes = DraggedScenes();
            var moving = DraggedSceneObjects();
            var prefabs = DraggedPrefabs();
            MixerUi.Show(dragLine, false);
            if (scenes.Count == 0 && moving.Count == 0 && prefabs.Count == 0) return;
            try
            {
                // The place under the pointer now: the rows may have been rebuilt (an import, another tool) since the last
                // drag update, so the row index it kept may name another object.
                DragOver(evt.mousePosition);
                MixerUi.Show(dragLine, false);
                if (DragAndDrop.visualMode == DragAndDropVisualMode.Rejected) return;
                DragAndDrop.AcceptDrag();
                var target = dropRow >= 0 ? model[dropRow] : null;
                // As Unity's Hierarchy: Alt opens the scenes without loading them.
                if (scenes.Count > 0) DropScenes(scenes, target, dropZone, evt.altKey);
                // As Unity's Hierarchy after a drop: the objects moved are the selection (the press selected nothing).
                else if (moving.Count > 0) { if (target != null && Move(moving, target, dropZone)) Selection.objects = moving.ToArray<Object>(); }
                else DropPrefabs(prefabs, target, dropZone);
            }
            finally
            {
                EndDrag();
                evt.StopPropagation();
            }
        }

        // ---- Scene assets dropped: opened beside the others, as Unity's Hierarchy does ----------------------------------

        // Why scenes cannot be opened now, or null.
        private static string ScenesRefused()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "Scenes open from the Hierarchy outside Play mode.";
            if (PrefabStageUtility.GetCurrentPrefabStage() != null) return "Scenes open once Prefab Mode is closed.";
            return null;
        }

        // Where dropped scenes go: before a scene whose header's upper half is under the pointer, else after the scene of
        // the row under it (after the last scene below the rows). The line shows that place between the scenes.
        private void UpdateSceneDrop(Vector2 worldPosition)
        {
            var local = list.WorldToLocal(worldPosition);
            int index = list.ItemAt(local);
            dropRow = index; dropZone = DropZone.Below;
            // Over the search bar or the footer (a drag scrolling at the edge): no drop there.
            if (!list.Viewport.worldBound.Contains(worldPosition)) { dropRow = -1; dropZone = DropZone.None; MixerUi.Show(dragLine, false); return; }
            int last = model.Count - 1;
            float y;
            if (index >= 0 && model[index].IsScene && list.ChangeCoordinatesTo(list.Viewport, local).y - list.TopOf(index) < list.HeightOf(index) * 0.5f)
            {
                dropZone = DropZone.Above;
                y = list.TopOf(index);
            }
            else
            {
                if (index >= 0) { last = index; while (last + 1 < model.Count && !model[last + 1].IsScene) last++; }
                else dropRow = -1;
                y = last >= 0 ? list.TopOf(last) + list.HeightOf(last) - 2f : 0f;
            }
            // The place may be off screen (a long scene): the line waits at the list's edge, toward it.
            y = Mathf.Clamp(y, 0f, Mathf.Max(0f, list.ViewportHeight - 2f));
            MixerUi.Show(dragLine, true);
            dragLine.EnableInClassList("mxh-dragline--onto", false);
            dragLine.style.left = 2f;
            dragLine.style.top = y;
            dragLine.style.height = 2f;
        }

        /// <summary>
        /// Opens dropped scene assets additively, as Unity's Hierarchy does: before <paramref name="target"/>'s scene when
        /// dropped above its header (<see cref="DropZone.Above"/>), else after the scene of <paramref name="target"/>, or
        /// after every scene without one; in the order dragged; without loading them when <paramref name="unloaded"/> (Alt).
        /// A scene already open is not opened again: its header is shown. Nothing is recorded for Undo and no scene is
        /// made dirty (as Unity). Refused in Play mode and Prefab Mode. Returns the scenes opened.
        /// </summary>
        internal List<Scene> DropScenes(IList<SceneAsset> assets, HierarchyRow target, DropZone zone, bool unloaded)
        {
            var opened = new List<Scene>();
            string refused = ScenesRefused();
            if (refused != null) { toasts.Show(refused, true); return opened; }
            Scene shown = default;
            var failed = new List<string>();
            foreach (var asset in assets)
            {
                string path = asset != null ? AssetDatabase.GetAssetPath(asset) : null;
                if (string.IsNullOrEmpty(path)) continue;
                var open = SceneManager.GetSceneByPath(path);
                if (open.IsValid()) { shown = open; continue; }
                // One scene that does not open (a broken file, a missing dependency) leaves the others to open and be placed.
                try
                {
                    var scene = OpenSceneAdditive(path, unloaded ? OpenSceneMode.AdditiveWithoutLoading : OpenSceneMode.Additive);
                    if (scene.IsValid()) opened.Add(scene); else failed.Add(asset.name);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    failed.Add(asset.name + " (" + e.Message + ")");
                }
            }
            // Opened scenes come last: placed before or after the target's scene, keeping their order.
            var anchor = target != null ? target.Scene : default;
            if (opened.Count > 0 && anchor.IsValid() && !opened.Contains(anchor))
            {
                if (zone == DropZone.Above && target.IsScene)
                    foreach (var scene in opened) EditorSceneManager.MoveSceneBefore(scene, anchor);
                else
                    for (int i = opened.Count - 1; i >= 0; i--) EditorSceneManager.MoveSceneAfter(opened[i], anchor);
            }
            if (opened.Count > 0) shown = opened[opened.Count - 1];
            else if (shown.IsValid() && failed.Count == 0) toasts.Show(shown.name + " is already open.");
            if (failed.Count > 0) toasts.Show("Could not open " + string.Join(", ", failed) + ".", true);
            ResetRows();
            RebuildNow();
            if (shown.IsValid())
            {
                int index = model.Rows.FindIndex(r => r.IsScene && r.Scene == shown);
                if (index >= 0) list.Reveal(index);
            }
            return opened;
        }

        // ---- Scrolling at the list's edges while a drag rests there ----------------------------------------------------

        // The band at the top and bottom of the list where a drag scrolls it, and the speeds (rows a second) at its inner
        // edge and at the list's edge (or past it inside this window: over the search bar or the footer).
        internal const float EdgeBand = 32f, EdgeSlowest = 3f, EdgeFastest = 30f;
        [NonSerialized] private Vector2 edgePointer;
        [NonSerialized] private double edgeLast;
        [NonSerialized] private bool edgeOverTrusted;
        [NonSerialized] private IVisualElementScheduledItem edgeTimer;

        /// <summary>
        /// Whether the pointer is still over this window (screen coordinates from the system): a drag that went on into
        /// another window without this one hearing of it stops the scrolling. Tests replace it (their window is off screen).
        /// </summary>
        internal static Func<MixerHierarchyWindow, bool> PointerOverWindow = window => window.PointerOnScreenIsOver();

        /// <summary>Whether a drag is scrolling the list (tests).</summary>
        internal bool EdgeScrolling => edgeTimer != null && edgeTimer.isActive;

        /// <summary>
        /// Rows a second to scroll for a drag at <paramref name="y"/> in a list from <paramref name="top"/> to
        /// <paramref name="bottom"/> (window points): negative toward the top, 0 outside the bands. Grows with the square
        /// of how far into the band the pointer is, so the first points of the band creep and its edge runs. Past the
        /// list's edge it is the fastest: callers only ask for points inside the window (<see cref="EdgeSpeedAt"/>).
        /// </summary>
        internal static float EdgeSpeed(float y, float top, float bottom)
        {
            float band = Mathf.Min(EdgeBand, (bottom - top) / 4f);
            if (band <= 0f) return 0f;
            if (y < top + band) { float d = Mathf.Clamp01((top + band - y) / band); return -Mathf.Lerp(EdgeSlowest, EdgeFastest, d * d); }
            if (y > bottom - band) { float d = Mathf.Clamp01((y - (bottom - band)) / band); return Mathf.Lerp(EdgeSlowest, EdgeFastest, d * d); }
            return 0f;
        }

        // The speed for a drag of what this list takes at a point of the window: 0 outside the window (beside it, above or
        // below it) and for anything it would refuse (a material, a script).
        private float EdgeSpeedAt(Vector2 point)
        {
            if (list == null || root == null || !root.worldBound.Contains(point) || !DragAccepted()) return 0f;
            var bounds = list.Viewport.worldBound;
            return EdgeSpeed(point.y, bounds.yMin, bounds.yMax);
        }

        // Every drag over the window (on the way to any row, button or field): where the pointer is, and the scrolling
        // started when it is in a band. The timer scrolls while the pointer rests (no events come then).
        private void TrackEdgeDrag(DragUpdatedEvent evt)
        {
            edgePointer = evt.mousePosition;
            // The pointer is over this window now: a check that says otherwise (displays scaled differently) is not
            // listened to for this drag.
            edgeOverTrusted = PointerOverWindow(this);
            if (EdgeSpeedAt(edgePointer) == 0f) { StopEdgeScroll(); return; }
            if (EdgeScrolling) return;
            edgeLast = EditorApplication.timeSinceStartup;
            if (edgeTimer == null) edgeTimer = root.schedule.Execute(EdgeTick).Every(16);
            else edgeTimer.Resume();
        }

        // What a drop on this list takes: scene assets, scene objects, prefabs and models.
        private bool DragAccepted()
        {
            return DraggedScenes().Count > 0 || DraggedSceneObjects().Count > 0 || DraggedPrefabs().Count > 0;
        }

        private void StopEdgeScroll()
        {
            if (edgeTimer != null) edgeTimer.Pause();
        }

        // The window goes (closed, a script reload): its timer with it.
        private void DisposeEdgeScroll()
        {
            StopEdgeScroll();
            edgeTimer = null;
        }

        private void EdgeTick()
        {
            double now = EditorApplication.timeSinceStartup;
            float seconds = (float)Math.Min(0.1, Math.Max(0.0, now - edgeLast));
            edgeLast = now;
            if ((edgeOverTrusted && !PointerOverWindow(this)) || !ScrollAtEdge(seconds)) StopEdgeScroll();
        }

        /// <summary>
        /// Scrolls for <paramref name="seconds"/> at the speed of the drag's place in the edge bands, then shows the drop
        /// for what is now under the resting pointer, as a drag update would (a bone's button first, then the row). False
        /// when there is nothing to scroll (out of the bands or the window, at the end, nothing this list takes).
        /// </summary>
        internal bool ScrollAtEdge(float seconds)
        {
            float speed = EdgeSpeedAt(edgePointer);
            if (speed == 0f) return false;
            double before = list.First;
            list.SetFirst(before + speed * seconds);
            if (Math.Abs(list.First - before) < 0.0001d) return speed < 0f ? before > 0.0001d : before < list.MaxFirst - 0.0001d;
            HoverAt(edgePointer);
            return true;
        }

        // The drop feedback for what is under a resting pointer: a bone's button lit (others put out), else the row's line.
        internal void HoverAt(Vector2 point)
        {
            var picked = root.panel != null ? root.panel.Pick(point) : null;
            Button bone = null;
            for (var e = picked; e != null && e != root; e = e.parent)
                if (e is Button b && b.ClassListContains("mxh-bone")) { bone = b; break; }
            foreach (var lit in root.Query(className: "mxh-bone--drop").ToList()) if (lit != bone) lit.RemoveFromClassList("mxh-bone--drop");
            if (bone != null && bone.enabledInHierarchy && bone.userData is Func<QuickBones, Transform> which)
            {
                VisualElement row = bone;
                while (row != null && !row.ClassListContains("mxh-row")) row = row.parent;
                if (row != null && DragOverBone(bone, row, which)) return;
            }
            if (!DragOver(point)) MixerUi.Show(dragLine, false);
        }

        // The system's pointer over this window's place on screen (Windows; elsewhere, true: the drag's own events stop it).
        private bool PointerOnScreenIsOver()
        {
#if UNITY_EDITOR_WIN
            if (!GetCursorPos(out var cursor)) return true;
            float scale = EditorGUIUtility.pixelsPerPoint;
            var at = new Vector2(cursor.X / scale, cursor.Y / scale);
            var place = position;
            // A few points of slack for rounding between the system's pixels and the window's points.
            place.xMin -= 4f; place.yMin -= 24f; place.xMax += 4f; place.yMax += 4f;
            return place.Contains(at);
#else
            return true;
#endif
        }

#if UNITY_EDITOR_WIN
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct CursorPoint { public int X, Y; }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out CursorPoint point);
#endif

        // Only the topmost of the moved objects move; their descendants follow.
        private static List<GameObject> TopMost(List<GameObject> moving) =>
            moving.Where(g => !moving.Any(o => o != g && g.transform.IsChildOf(o.transform))).ToList();

        /// <summary>
        /// Why <paramref name="roots"/> cannot go under or beside <paramref name="anchor"/> (null for a scene's root), or
        /// null when they can.
        /// </summary>
        private static string MoveRefusal(List<GameObject> roots, GameObject anchor)
        {
            if (roots.Any(IsStageRoot)) return "The prefab's root stays where it is.";
            // Unity cannot restructure a prefab instance: what it holds moves once the prefab is opened or unpacked.
            var locked = roots.FirstOrDefault(IsLockedInPrefab);
            if (locked != null) return locked.name + " is part of a prefab instance: open the prefab, or unpack the instance, to move it.";
            if (anchor != null && roots.Any(go => anchor.transform.IsChildOf(go.transform))) return "An object cannot go under its own child.";
            return null;
        }

        // True when the objects moved.
        private bool Move(List<GameObject> moving, HierarchyRow target, DropZone zone)
        {
            var roots = TopMost(moving);
            if (target.Object != null && roots.Contains(target.Object)) return false; // released where it was
            string refusal = MoveRefusal(roots, target.IsScene ? null : target.Object);
            if (refusal != null) { toasts.Show(refusal, true); return false; }
            if (target.IsDontDestroyOnLoad) { toasts.Show("Objects go to DontDestroyOnLoad from their scripts in Play mode.", true); return false; }
            // Their paths in their avatars before the move: the animations bound to them are offered to follow.
            var captured = AnimationRepath.Capture(roots);
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Move " + (roots.Count == 1 ? roots[0].name : roots.Count + " objects"));
            if (target.IsScene)
            {
                if (!target.Scene.isLoaded) return false;
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null && stage.scene == target.Scene && stage.prefabContentsRoot != null)
                {
                    // A prefab has one root: what is dropped on its row goes under it.
                    foreach (var go in roots) Undo.SetTransformParent(go.transform, stage.prefabContentsRoot.transform, "Move " + go.name);
                    model.SetExpanded(stage.prefabContentsRoot.GetInstanceID(), true);
                }
                else
                {
                    foreach (var go in roots) { ToScene(go, target.Scene); if (go.transform.parent != null) Undo.SetTransformParent(go.transform, null, "Move to scene"); }
                }
                AskRepath(captured);
                RebuildAfterEdit();
                return true;
            }
            var anchor = target.Object;
            if (anchor == null) return false;
            if (zone == DropZone.Onto || IsStageRoot(anchor))
            {
                foreach (var go in roots)
                {
                    ToScene(go, anchor.scene);
                    Undo.SetTransformParent(go.transform, anchor.transform, "Move " + go.name);
                }
                model.SetExpanded(anchor.GetInstanceID(), true);
            }
            else
            {
                var parent = anchor.transform.parent;
                int index = anchor.transform.GetSiblingIndex() + (zone == DropZone.Below ? 1 : 0);
                foreach (var go in roots)
                {
                    ToScene(go, anchor.scene);
                    if (go.transform.parent == parent && go.transform.GetSiblingIndex() < index) index--;
                    Undo.SetTransformParent(go.transform, parent, "Move " + go.name);
                    // The order goes through Undo too: a reorder under the same parent records nothing else.
                    Undo.SetSiblingIndex(go.transform, index++, "Move " + go.name);
                }
            }
            AskRepath(captured);
            RebuildAfterEdit();
            return true;
        }

        // Unity moves only scene roots to another scene: a child leaves its parent first.
        private static void ToScene(GameObject go, Scene scene)
        {
            if (go.scene == scene || !scene.IsValid() || !scene.isLoaded) return;
            if (go.transform.parent != null) Undo.SetTransformParent(go.transform, null, "Move " + go.name);
            Undo.MoveGameObjectToScene(go, scene, "Move " + go.name);
        }

        // A part of a prefab instance that is not its outermost root nor added to it.
        private static bool IsLockedInPrefab(GameObject go) =>
            PrefabUtility.IsPartOfPrefabInstance(go) && PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go && !PrefabUtility.IsAddedGameObjectOverride(go);

        private void DropPrefabs(List<GameObject> prefabs, HierarchyRow target, DropZone zone)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            Transform parent = null;
            int sibling = -1;
            Scene scene;
            if (target == null || target.IsScene)
            {
                scene = target != null ? target.Scene : stage != null ? stage.scene : SceneManager.GetActiveScene();
                if (target != null && (!scene.isLoaded || target.IsDontDestroyOnLoad)) return;
                if (stage != null && stage.scene == scene && stage.prefabContentsRoot != null) parent = stage.prefabContentsRoot.transform;
            }
            else
            {
                scene = target.Object.scene;
                if (zone == DropZone.Onto || IsStageRoot(target.Object)) parent = target.Object.transform;
                else { parent = target.Object.transform.parent; sibling = target.Object.transform.GetSiblingIndex() + (zone == DropZone.Below ? 1 : 0); }
            }
            var made = new List<Object>();
            foreach (var prefab in prefabs)
            {
                var instance = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
                if (instance == null) continue;
                Undo.RegisterCreatedObjectUndo(instance, "Drop " + prefab.name);
                if (parent != null) Undo.SetTransformParent(instance.transform, parent, false, "Drop " + prefab.name);
                if (sibling >= 0) Undo.SetSiblingIndex(instance.transform, sibling++, "Drop " + prefab.name);
                made.Add(instance);
            }
            if (made.Count > 0) Selection.objects = made.ToArray();
            dropRow = -1;
            RebuildAfterEdit();
        }

        // ---- Scenes -------------------------------------------------------------------------------------------------

        /// <summary>
        /// Unload Scene (<paramref name="remove"/> false) or Remove Scene, as Unity's Hierarchy does them: never in Play
        /// mode nor for the last scene; uncommitted Mixer edits of meshes in it are asked about, then a scene with
        /// changes asks to be saved (Cancel keeps it open). An untitled scene can only be removed. True when it closed.
        /// </summary>
        internal static bool CloseScene(Scene scene, bool remove)
        {
            if (!scene.IsValid() || EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.sceneCount <= 1 || IsPrefabStageScene(scene)) return false;
            if (!remove && (!scene.isLoaded || string.IsNullOrEmpty(scene.path))) return false;
            if (scene.isLoaded)
            {
                var edited = MixerSession.Targets.Where(t => t.Alive && t.Renderer.gameObject.scene == scene).ToList();
                if (!MixerConfirm.DropEdits(edited, remove ? "Remove Scene" : "Unload Scene", "They go with the scene.")) return false;
                if (scene.isDirty && AskToSaveScene != null && !AskToSaveScene(scene)) return false;
            }
            return EditorSceneManager.CloseScene(scene, remove);
        }

        // ---- Context menu -------------------------------------------------------------------------------------------

        private void BuildContextMenu(ContextualMenuPopulateEvent evt)
        {
            int index = list.ItemAt(list.WorldToLocal(evt.mousePosition));
            var row = model[index];
            var menu = evt.menu;
            bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
            if (row != null && row.IsScene)
            {
                var scene = row.Scene;
                if (row.IsDontDestroyOnLoad) return;
                if (IsPrefabStageScene(scene))
                {
                    menu.AppendAction("Create Empty", _ => CreateEmpty(false));
                    return;
                }
                var normal = DropdownMenuAction.Status.Normal;
                var disabled = DropdownMenuAction.Status.Disabled;
                menu.AppendAction("Set Active Scene", _ => SceneManager.SetActiveScene(scene), scene.isLoaded && scene != SceneManager.GetActiveScene() ? normal : disabled);
                menu.AppendAction("Save Scene", _ => EditorSceneManager.SaveScene(scene), scene.isLoaded && scene.isDirty && !playing ? normal : disabled);
                menu.AppendSeparator();
                if (!scene.isLoaded)
                    menu.AppendAction("Load Scene", _ => { EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Additive); RebuildAfterEdit(); }, !playing && !string.IsNullOrEmpty(scene.path) ? normal : disabled);
                else
                    menu.AppendAction("Unload Scene", _ => { CloseScene(scene, false); RebuildAfterEdit(); }, !playing && SceneManager.sceneCount > 1 && !string.IsNullOrEmpty(scene.path) ? normal : disabled);
                menu.AppendAction("Remove Scene", _ => { CloseScene(scene, true); RebuildAfterEdit(); }, !playing && SceneManager.sceneCount > 1 ? normal : disabled);
                menu.AppendSeparator();
                menu.AppendAction("Create Empty", _ =>
                {
                    var go = new GameObject("GameObject");
                    Undo.RegisterCreatedObjectUndo(go, "Create Empty");
                    Place(go, null, scene);
                    Selection.activeGameObject = go;
                    renamingId = go.GetInstanceID();
                    RebuildAfterEdit();
                }, scene.isLoaded ? normal : disabled);
                return;
            }
            var go0 = row?.Object;
            var selected = Selection.gameObjects.Where(g => g != null && g.scene.IsValid()).ToList();
            menu.AppendAction("Create Empty", _ => CreateEmpty(false));
            menu.AppendAction("Create Empty Child", _ => CreateEmpty(true, go0), go0 != null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            menu.AppendAction("3D Object/Cube", _ => CreatePrimitive(PrimitiveType.Cube));
            menu.AppendAction("3D Object/Sphere", _ => CreatePrimitive(PrimitiveType.Sphere));
            menu.AppendAction("3D Object/Plane", _ => CreatePrimitive(PrimitiveType.Plane));
            menu.AppendAction("Light/Directional Light", _ => CreateLight(LightType.Directional));
            menu.AppendAction("Light/Point Light", _ => CreateLight(LightType.Point));
            menu.AppendAction("Camera", _ => { var go = new GameObject("Camera"); go.AddComponent<Camera>(); Undo.RegisterCreatedObjectUndo(go, "Create Camera"); Place(go, null); Selection.activeGameObject = go; RebuildAfterEdit(); });
            AppendGameObjectMenu(menu);
            if (go0 == null) return;
            menu.AppendSeparator();
            menu.AppendAction("Rename", _ => BeginRename(go0));
            menu.AppendAction("Duplicate", _ => Duplicate());
            menu.AppendAction("Delete", _ => DeleteSelection());
            menu.AppendAction("Copy", _ => Copy());
            menu.AppendAction("Cut", _ => Cut());
            menu.AppendAction(HasCut ? "Paste (move what was cut)" : "Paste", _ => Paste());
            menu.AppendAction(HasCut ? "Paste as Child (move what was cut)" : "Paste as Child", _ => PasteAsChild(go0));
            // One state for the whole selection, from the clicked row (as Unity does), not a flip per object.
            bool activate = !go0.activeSelf;
            menu.AppendAction(activate ? "Activate" : "Deactivate", _ => { foreach (var g in selected) { Undo.RecordObject(g, activate ? "Activate" : "Deactivate"); g.SetActive(activate); } RebuildAfterEdit(); });
            menu.AppendAction("Set as Default Parent", _ => EditorUtility.SetDefaultParentObject(go0), PrefabStageUtility.GetCurrentPrefabStage() == null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            menu.AppendAction("Clear Default Parent", _ => EditorUtility.ClearDefaultParentObject());
            menu.AppendSeparator();
            if (row.PrefabInstance)
            {
                menu.AppendAction("Prefab/Select Asset", _ => { var asset = PrefabUtility.GetCorrespondingObjectFromSource(go0); if (asset != null) { Selection.activeObject = asset; EditorGUIUtility.PingObject(asset); } });
                menu.AppendAction("Prefab/Open Asset", _ => { var asset = PrefabUtility.GetCorrespondingObjectFromSource(go0); if (asset != null) AssetDatabase.OpenAsset(asset); });
                menu.AppendAction("Prefab/Unpack", _ => { foreach (var g in selected) if (PrefabUtility.IsAnyPrefabInstanceRoot(g)) PrefabUtility.UnpackPrefabInstance(g, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction); RebuildAfterEdit(); });
                menu.AppendAction("Prefab/Unpack Completely", _ => { foreach (var g in selected) if (PrefabUtility.IsAnyPrefabInstanceRoot(g)) PrefabUtility.UnpackPrefabInstance(g, PrefabUnpackMode.Completely, InteractionMode.UserAction); RebuildAfterEdit(); });
            }
            menu.AppendAction("Properties…", _ => EditorUtility.OpenPropertyEditor(go0));
            menu.AppendSeparator();
            bool excluded = row.Excluded;
            menu.AppendAction(excluded ? "Blender/Send to Blender" : "Blender/Keep out of Blender", _ => SetExcluded(selected, !excluded));
            menu.AppendAction("Blender/Open scene in Blender", _ => { string error = BlenderProjectLauncher.Open(); if (error != null) toasts.Show(error, true); });
            var renderers = selected.SelectMany(g => g.GetComponents<Renderer>()).Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).ToList();
            if (renderers.Count > 0)
            {
                menu.AppendAction("Mixer/Sculpt", _ => { EditIn(renderers, MixerMode.Sculpt); });
                menu.AppendAction("Mixer/Paint weights", _ => { EditIn(renderers, MixerMode.Weights); });
                menu.AppendAction("Mixer/Render with Blender", _ => { MixerWindow.Open(); MixerSession.Say("Pick the Render mode in Mixer.", false); });
            }
        }

        // Unity's Hierarchy runs its context menu's GameObject items once per selected object, each with that object as
        // the item's MenuCommand.context (items written for that menu read it). Internal; without it they run as from
        // the main menu.
        private static readonly System.Reflection.MethodInfo ExecuteOnGameObjects =
            typeof(EditorApplication).GetMethod("ExecuteMenuItemOnGameObjects", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public, null, new[] { typeof(string), typeof(GameObject[]) }, null);

        private static void RunGameObjectItem(string path)
        {
            var selected = Selection.gameObjects.Where(g => g != null && g.scene.IsValid()).ToArray();
            if (ExecuteOnGameObjects != null && selected.Length > 0)
            {
                try { ExecuteOnGameObjects.Invoke(null, new object[] { path, selected }); return; }
                catch (System.Reflection.TargetInvocationException) { }
            }
            EditorApplication.ExecuteMenuItem(path);
        }

        // Unity's GameObject menu, with what other tools add to it (ReFit, My Avatar, VRCFury, Modular Avatar...): they
        // act on the selection, as from Unity's Hierarchy.
        private static void AppendGameObjectMenu(DropdownMenu menu)
        {
            string[] items;
            try { items = Unsupported.GetSubmenus("GameObject"); }
            catch (Exception) { return; }
            if (items == null || items.Length == 0) return;
            menu.AppendSeparator();
            foreach (string item in items)
            {
                if (string.IsNullOrEmpty(item) || !item.StartsWith("GameObject/", StringComparison.Ordinal)) continue;
                string path = item;
                menu.AppendAction(path, _ => RunGameObjectItem(path));
            }
        }

        private void EditIn(List<Renderer> renderers, MixerMode mode)
        {
            MixerWindow.Open();
            var window = GetWindow<MixerWindow>();
            foreach (var r in renderers) window.Edit(r);
            // The clicked mesh is the one painted or sculpted (its own bone indices), not the last one opened.
            var first = renderers.Select(MixerSession.TargetOf).FirstOrDefault(t => t != null && t.Alive);
            if (first != null) MixerModes.Enter(mode, first);
        }

        private void CreatePrimitive(PrimitiveType type)
        {
            var go = GameObject.CreatePrimitive(type);
            Undo.RegisterCreatedObjectUndo(go, "Create " + type);
            var parent = SceneParent();
            Place(go, parent != null ? parent.transform : null);
            Selection.activeGameObject = go;
            RebuildAfterEdit();
        }

        private void CreateLight(LightType type)
        {
            var go = new GameObject(type + " Light");
            go.AddComponent<Light>().type = type;
            Undo.RegisterCreatedObjectUndo(go, "Create Light");
            Place(go, null);
            Selection.activeGameObject = go;
            RebuildAfterEdit();
        }

        /// <summary>
        /// Keeps objects (and their children) out of the Blender project, or sends them again. Each object's own scene
        /// keeps the exclusion (where the link and <see cref="MixerLink.IsKeptOutOfBlender"/> read it).
        /// </summary>
        internal static void SetExcluded(IEnumerable<GameObject> objects, bool excluded)
        {
            bool any = false;
            foreach (var group in objects.Where(g => g != null && g.scene.IsValid()).GroupBy(g => g.scene))
            {
                var settings = MixerLinkService.SettingsFor(group.Key, create: excluded);
                if (settings == null) continue; // nothing was kept out of that scene: nothing to send back
                Undo.RecordObject(settings, excluded ? "Keep out of Blender" : "Send to Blender");
                foreach (var go in group)
                {
                    string id = SceneGraphExporter.IdOf(go);
                    if (excluded) { if (!settings.excludedIds.Contains(id)) settings.excludedIds.Add(id); }
                    else settings.excludedIds.Remove(id);
                }
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
                any = true;
            }
            if (!any) return;
            MixerLinkService.SendGraph(force: true);
            MixerLinkService.NoteSettingsChanged();
        }
    }
}
