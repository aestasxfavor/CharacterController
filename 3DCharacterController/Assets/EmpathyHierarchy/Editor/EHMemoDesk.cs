#if UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace EmpathyHierarchy
{
    // Own file: Unity reopens a docked window after a restart only if its script file carries the class name.
    /// <summary>
    /// Memo Desk: a dockable tab. Drop GameObjects from the Hierarchy to pin a memo to them.
    /// Each memo = object bar (same look as the Hierarchy row) + note (light markdown, 1 or 2 columns).
    /// Click a bar to select the object; drag a bar to reorder; the active bar shows a remove strip.
    /// </summary>
    public class EHMemoDesk : EditorWindow
    {
        VisualElement _list, _empty, _dropHint;
        Label _count;
        Button _foldAll, _deleteMode;
        internal bool DeleteMode;
        internal static VisualElement MenuLayer; // window root: floating menus go here
        internal static ScrollView ScrollRef;    // the list's scroll view (memos follow the caret)
        readonly Dictionary<string, GameObject> _resolved = new Dictionary<string, GameObject>();
        readonly List<EHMemoCard> _cards = new List<EHMemoCard>();
        internal bool Reordering;
        bool _barsDirty;

        [MenuItem("Tools/Empathy Hierarchy/Memo Desk", false, 21)]
        public static void Open()
        {
            var w = GetWindow<EHMemoDesk>();
            w.titleContent = new GUIContent("Memo Desk", EditorGUIUtility.IconContent("TextAsset Icon").image);
            w.minSize = new Vector2(240f, 160f);
            w.Show();
        }

        void OnEnable()
        {
            EditorApplication.delayCall += SweepImages;
            EHStore.Changed += MarkBarsDirty;
            EditorApplication.hierarchyChanged += MarkBarsDirty;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
        }

        void OnDisable()
        {
            EHStore.Changed -= MarkBarsDirty;
            EditorApplication.hierarchyChanged -= MarkBarsDirty;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
        }

        /// <summary>Deletes memo pictures that no memo page refers to any more.</summary>
        internal static void SweepImages()
        {
            var texts = new List<string>();
            foreach (var e in EHMemoStore.instance.entries)
            {
                texts.Add(e.text); texts.Add(e.text2);
                foreach (var p in e.pages) { texts.Add(p.text); texts.Add(p.text2); }
            }
            EHMemoImages.Sweep(texts);
        }

        void OnSceneOpened(UnityEngine.SceneManagement.Scene s, OpenSceneMode m) { _resolved.Clear(); MarkBarsDirty(); }
        void OnSceneClosed(UnityEngine.SceneManagement.Scene s) { _resolved.Clear(); MarkBarsDirty(); }

        // bars are refreshed at most once per editor tick, only when something changed
        void MarkBarsDirty()
        {
            if (_barsDirty || rootVisualElement == null) return;
            _barsDirty = true;
            rootVisualElement.schedule.Execute(() =>
            {
                _barsDirty = false;
                foreach (var c in _cards) c.RefreshBar();
            });
        }

        void CreateGUI()
        {
            var root = rootVisualElement;
            MenuLayer = root;
            root.style.backgroundColor = EHTheme.Bg;
            root.style.paddingLeft = 8; root.style.paddingRight = 8; root.style.paddingTop = 6;

            // header
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.height = 26;
            header.style.marginBottom = 4;
            var title = new Label("MEMO DESK");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.fontSize = 11;
            title.style.color = EHTheme.Dim;
            header.Add(title);
            _count = new Label();
            _count.style.fontSize = 10;
            _count.style.color = EHTheme.Dim;
            _count.style.marginLeft = 6;
            _count.style.minWidth = 18;
            header.Add(_count);
            // text size for every memo (next to the title, so the buttons on the right can't push it around)
            var sizeIcon = new Label("Aa") { tooltip = "Memo text size" };
            sizeIcon.style.color = EHTheme.Dim;
            sizeIcon.style.fontSize = 11;
            sizeIcon.style.marginLeft = 6;
            sizeIcon.style.marginRight = 2;
            header.Add(sizeIcon);
            // 10 steps (80% … 170%), applied right away while dragging
            var size = new SliderInt(0, 9) { value = Mathf.RoundToInt((MemoColumn.Scale - 0.8f) * 10f), tooltip = "Memo text size" };
            size.style.width = 90;
            size.style.marginRight = 8;
            size.RegisterValueChangedCallback(e =>
            {
                if (e.newValue == e.previousValue) return;
                MemoColumn.Scale = 0.8f + e.newValue * 0.1f;
                Rebuild();
            });
            header.Add(size);
            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            header.Add(spacer);
            _deleteMode = MemoUI.SmallButton("Delete Mode", "Delete mode: click an object bar to show its remove button", ToggleDeleteMode);
            _deleteMode.style.marginRight = 4;
            _deleteMode.style.width = 110;
            header.Add(_deleteMode);
            _foldAll = MemoUI.SmallButton("Fold all", "Fold or unfold every memo", ToggleFoldAll);
            _foldAll.style.width = 80;
            header.Add(_foldAll);
            root.Add(header);

            // divider: a little distance between the header and the first memo
            var divider = new VisualElement();
            divider.style.height = 1;
            divider.style.backgroundColor = EHTheme.Divider;
            divider.style.marginBottom = 8;
            root.Add(divider);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            ScrollRef = scroll;
            root.Add(scroll);
            _list = new VisualElement();
            _list.style.paddingBottom = 12;
            scroll.Add(_list);

            _empty = MemoUI.Hint("Drag a GameObject from the Hierarchy here\nto pin a memo to it.");
            root.Add(_empty);

            // drop highlight over the whole window
            _dropHint = new VisualElement { pickingMode = PickingMode.Ignore };
            _dropHint.style.position = Position.Absolute;
            _dropHint.style.left = 4; _dropHint.style.right = 4; _dropHint.style.top = 4; _dropHint.style.bottom = 4;
            MemoUI.Radius(_dropHint, 8);
            MemoUI.Border(_dropHint, EHTheme.Point, 2f);
            _dropHint.style.backgroundColor = EHDraw.WithAlpha(EHTheme.Point, 0.06f);
            _dropHint.style.display = DisplayStyle.None;
            root.Add(_dropHint);

            root.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            root.RegisterCallback<DragPerformEvent>(OnDragPerform);
            root.RegisterCallback<DragLeaveEvent>(_ => _dropHint.style.display = DisplayStyle.None);
            root.RegisterCallback<DragExitedEvent>(_ => _dropHint.style.display = DisplayStyle.None);

            Rebuild();
        }

        // ------------------------------------------------------------------ list

        internal void Rebuild()
        {
            if (_list == null) return;
            _pagesMenu?.Close();
            _list.Clear();
            _cards.Clear();
            var entries = EHMemoStore.instance.entries;
            foreach (var entry in entries)
            {
                var card = new EHMemoCard(this, entry);
                _cards.Add(card);
                _list.Add(card);
            }
            _empty.style.display = entries.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _count.text = entries.Count > 0 ? entries.Count.ToString() : "";
            UpdateFoldAllLabel();
        }

        internal GameObject Resolve(MemoEntry e)
        {
            if (_resolved.TryGetValue(e.id, out var go) && go != null) return go;
            go = null;
            if (GlobalObjectId.TryParse(e.id, out var gid))
                go = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) as GameObject;
            if (go != null) _resolved[e.id] = go;
            else _resolved.Remove(e.id);
            return go;
        }


        void ToggleDeleteMode()
        {
            DeleteMode = !DeleteMode;
            _deleteMode.text = DeleteMode ? "Delete Mode On" : "Delete Mode";
            _deleteMode.style.backgroundColor = DeleteMode ? MemoUI.Danger : EHTheme.Card;
            _deleteMode.style.color = DeleteMode ? Color.white : EHTheme.Text;
            _deleteMode.userData = DeleteMode ? (object)true : null; // keeps the red while hovering
            foreach (var c in _cards) c.RefreshDeleteMode();
            _pagesMenu?.Close();
        }

        internal void Remove(EHMemoCard card)
        {
            var store = EHMemoStore.instance;
            store.entries.Remove(card.Entry);
            store.SaveNow();
            SweepImages(); // its pictures go with it
            Rebuild();
        }

        internal static void Save() => EHMemoStore.instance.SaveNow();

        PagesMenu _pagesMenu;

        /// <summary>Opens the page list under a memo's page chip.</summary>
        internal void ShowPages(EHMemoCard card, VisualElement anchor)
        {
            if (_pagesMenu == null) _pagesMenu = new PagesMenu();
            if (_pagesMenu.parent == rootVisualElement && _pagesMenu.Card == card) { _pagesMenu.Close(); return; }
            _pagesMenu.Open(card, rootVisualElement, anchor, rootVisualElement.WorldToLocal(anchor.worldBound), DeleteMode);
        }

        void ToggleFoldAll()
        {
            var entries = EHMemoStore.instance.entries;
            bool anyOpen = false;
            foreach (var e in entries) if (!e.folded) { anyOpen = true; break; }
            foreach (var e in entries) e.folded = anyOpen;
            Save();
            foreach (var c in _cards) c.RefreshFold();
            UpdateFoldAllLabel();
        }

        internal void UpdateFoldAllLabel()
        {
            if (_foldAll == null) return;
            bool anyOpen = false;
            foreach (var e in EHMemoStore.instance.entries) if (!e.folded) { anyOpen = true; break; }
            _foldAll.text = anyOpen ? "Fold all" : "Unfold all";
        }

        // ------------------------------------------------------------------ reorder (drag a bar)

        internal void DragTo(EHMemoCard card, float worldY)
        {
            int from = _cards.IndexOf(card);
            if (from < 0) return;
            int to = from;
            for (int i = 0; i < _cards.Count; i++)
            {
                if (i == from) continue;
                var b = _cards[i].worldBound;
                if (i < from && worldY < b.center.y) { to = i; break; }
                if (i > from && worldY > b.center.y) to = i;
            }
            if (to == from) return;
            Reordering = true;
            var entries = EHMemoStore.instance.entries;
            // move the neighbours, never the dragged card itself (that would drop its pointer capture)
            while (from != to)
            {
                int n = to < from ? from - 1 : from + 1;
                var neighbour = _cards[n];
                neighbour.RemoveFromHierarchy();
                _list.Insert(from, neighbour);
                _cards[from] = neighbour;
                _cards[n] = card;
                var e = entries[from];
                entries[from] = entries[n];
                entries[n] = e;
                from = n;
            }
        }

        internal void EndDrag()
        {
            Save();
            rootVisualElement.schedule.Execute(() => Reordering = false).StartingIn(250);
        }

        // ------------------------------------------------------------------ drag & drop from the Hierarchy

        static bool IsSceneObject(UnityEngine.Object o) => o is GameObject g && !EditorUtility.IsPersistent(g);

        void OnDragUpdated(DragUpdatedEvent e)
        {
            bool any = false;
            foreach (var o in DragAndDrop.objectReferences) if (IsSceneObject(o)) { any = true; break; }
            DragAndDrop.visualMode = any ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            _dropHint.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void OnDragPerform(DragPerformEvent e)
        {
            _dropHint.style.display = DisplayStyle.None;
            DragAndDrop.AcceptDrag();
            var store = EHMemoStore.instance;
            int added = 0;
            string unsaved = null;
            foreach (var o in DragAndDrop.objectReferences)
            {
                if (!IsSceneObject(o)) continue;
                var go = (GameObject)o;
                if (string.IsNullOrEmpty(go.scene.path)) { unsaved = go.name; continue; }
                string id = GlobalObjectId.GetGlobalObjectIdSlow(go).ToString();
                if (store.entries.Exists(x => x.id == id)) continue;
                var entry = new MemoEntry { id = id };
                EHMemoCard.Snapshot(entry, go);
                store.entries.Add(entry);
                _resolved[id] = go;
                added++;
            }
            if (added > 0)
            {
                store.SaveNow();
                Rebuild();
            }
            if (unsaved != null) ShowNotification(new GUIContent("Save the scene first  (" + unsaved + ")"), 1.6);
        }
    }
}
#endif
