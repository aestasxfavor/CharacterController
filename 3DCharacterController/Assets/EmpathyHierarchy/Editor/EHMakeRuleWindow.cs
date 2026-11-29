#if UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace EmpathyHierarchy
{
    /// <summary>
    /// Small pop-up behind Edit Style's "Make Rule": the look is already chosen, only the conditions are picked here.
    /// Rule name (editable) · ☐ Name contains [object name] · or · ☐ Has component [✓ / + chips: click to pick]
    /// · into any of the three sets (the one in use first). Add needs a condition and a set.
    /// Starts from the object's own script (the usual reason to make a rule); without one, from its name.
    /// A click anywhere else closes it (nothing changes then: the objects keep their own look).
    /// </summary>
    class EHMakeRuleWindow : EditorWindow
    {
        GameObject[] _targets;
        ObjectStyle _look;
        string _ruleName, _nameWord;
        bool _useName, _useComps;
        readonly HashSet<RuleGroup> _sets = new HashSet<RuleGroup>();
        readonly List<string> _comps = new List<string>();
        readonly HashSet<string> _compOn = new HashSet<string>();
        Button _add;
        bool _closing;
        EHStyleWindow _owner; // the Edit Style window it belongs to (stays open beside it)
        bool _placed;
        const float Width = 400f;

        /// <summary>Right next to Edit Style, bottoms lined up (its Make Rule button is at the bottom); left side if no room.</summary>
        Vector2 Beside(float h)
        {
            var main = EditorGUIUtility.GetMainWindowPosition();
            if (_owner == null) return new Vector2(main.center.x - Width * 0.5f, main.center.y - h * 0.5f);
            var o = _owner.position;
            float x = o.xMax + 6f;
            if (x + Width > main.xMax - 4f) x = o.x - Width - 6f;
            x = Mathf.Clamp(x, main.x + 4f, main.xMax - Width - 4f);
            float y = Mathf.Clamp(o.yMax - h, main.y + 10f, main.yMax - h - 10f);
            return new Vector2(x, y);
        }

        public static void Open(EHStyleWindow owner, GameObject go, GameObject[] targets, ObjectStyle look)
        {
            if (go == null || owner == null) return;
            foreach (var old in Resources.FindObjectsOfTypeAll<EHMakeRuleWindow>()) { old._closing = true; old.Close(); }
            var w = CreateInstance<EHMakeRuleWindow>();
            w._owner = owner;
            w.Init(go, targets, look);
            w.titleContent = new GUIContent("Make Rule");
            var size = new Vector2(Width, 380);
            w.position = new Rect(w.Beside(size.y), size);
            w.minSize = new Vector2(Width, 200);
            w.ShowUtility();
            w.Focus();
        }

        void Init(GameObject go, GameObject[] targets, ObjectStyle look)
        {
            _targets = targets;
            _look = look.Clone();
            _look.id = null;
            _nameWord = go.name.Trim(EHRules.Symbols);
            _ruleName = _nameWord;

            // components on the object, minus the ones almost every object has (same list as "+ From selected")
            string script = null;
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null) continue;
                var n = c.GetType().Name;
                if (EHRules.CommonComponents.Contains(n) || _comps.Contains(n)) continue;
                _comps.Add(n);
                if (script == null && EHRules.IsOwnScript(c)) script = n;
            }

            // the project's own script first; without one, the name (components listed, none picked)
            if (script != null)
            {
                _useComps = true;
                _compOn.Add(script);
                _ruleName = script;
            }
            else _useName = true;

            _sets.Add(EHRules.instance.activeSet); // the set in use: shows right away
        }

        void CreateGUI()
        {
            rootVisualElement.style.backgroundColor = EHTheme.Bg;
            // the content keeps its natural height; the window follows it (more component chips = taller window)
            var root = new VisualElement();
            root.style.paddingLeft = 14; root.style.paddingRight = 14; root.style.paddingTop = 12; root.style.paddingBottom = 12;
            root.style.flexShrink = 0;
            rootVisualElement.Add(root);
            root.RegisterCallback<GeometryChangedEvent>(_ => FitHeight(root));
            root.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Escape) { CancelPopup(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);

            // everything about the rule in one box (like the Edit Rule window's RULE box)
            var group = new VisualElement();
            group.style.backgroundColor = EHTheme.GroupBg;
            group.style.paddingLeft = 10; group.style.paddingRight = 10; group.style.paddingTop = 8; group.style.paddingBottom = 10;
            group.style.flexShrink = 0;
            MemoUI.Radius(group, 8);
            MemoUI.Border(group, EHTheme.Divider, 1f);
            root.Add(group);
            var outer = root;
            root = group;

            // rule name
            root.Add(Caption("RULE NAME"));
            var nameField = new TextField { value = _ruleName };
            nameField.style.marginLeft = 0; nameField.style.marginRight = 0; nameField.style.marginBottom = 10;
            nameField.RegisterValueChangedCallback(e => _ruleName = e.newValue);
            root.Add(nameField);

            // name contains
            root.Add(Condition("Name contains", null, _useName, v => { _useName = v; Refresh(); }, out var nameChips));
            nameChips.Add(Chip(_nameWord, true, null));
            var orLabel = Caption("or");
            orLabel.style.marginTop = 4; orLabel.style.marginBottom = 2; orLabel.style.marginLeft = 2;
            root.Add(orLabel);

            // has component
            var compBox = Condition("Has component", "click to pick", _useComps, v => { _useComps = v; Refresh(); }, out var compChips);
            root.Add(compBox);
            if (_comps.Count == 0)
            {
                compBox.SetEnabled(false);
                compChips.Add(Caption("only common components (Transform, renderers…)"));
            }
            foreach (var n in _comps)
            {
                string comp = n;
                Label chip = null;
                chip = Chip(comp, _compOn.Contains(comp), () =>
                {
                    if (!_compOn.Remove(comp)) _compOn.Add(comp);
                    PaintChip(chip, _compOn.Contains(comp));
                    // picking a component turns the condition on
                    var check = compBox.Q<CheckBox>();
                    if (_compOn.Contains(comp) && check != null && !check.Value) check.Value = true;
                    Refresh();
                });
                compChips.Add(chip);
            }

            root = outer;

            // where it goes: any of the three sets; the one in use is picked first and marked "now using"
            root.Add(SpacedCaption("ADD TO"));
            var where = new VisualElement();
            where.style.flexDirection = FlexDirection.Row;
            var inUse = EHRules.instance.activeSet;
            var setNames = new[] { (RuleGroup.Naming, "Naming Rules"), (RuleGroup.Component, "Component Rules"), (RuleGroup.Custom, "Custom Rules") };
            for (int i = 0; i < setNames.Length; i++)
            {
                var g = setNames[i].Item1;
                var b = SetButton(setNames[i].Item2, g == inUse);
                if (i > 0) b.style.marginLeft = 4;
                PaintSetButton(b, _sets.Contains(g));
                b.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    if (!_sets.Remove(g)) _sets.Add(g);
                    PaintSetButton(b, _sets.Contains(g));
                    Refresh();
                });
                where.Add(b);
            }
            root.Add(where);

            // buttons
            var footer = new VisualElement();
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.justifyContent = Justify.FlexEnd;
            footer.style.marginTop = 10;
            var cancel = MemoUI.SmallButton("Cancel", "Close this pop-up (Edit Style stays open)", CancelPopup);
            cancel.style.height = 26; cancel.style.paddingLeft = 14; cancel.style.paddingRight = 14; cancel.style.marginRight = 6;
            footer.Add(cancel);
            _add = MemoUI.SmallButton("Add", null, Add);
            _add.userData = true; // own accent look (not the shared hover)
            _add.style.height = 26; _add.style.paddingLeft = 20; _add.style.paddingRight = 20;
            _add.style.backgroundColor = EHTheme.Accent;
            _add.style.color = EHTheme.AccentText;
            _add.style.unityFontStyleAndWeight = FontStyle.Bold;
            _add.RegisterCallback<PointerEnterEvent>(_ => _add.style.backgroundColor = Color.Lerp(EHTheme.Accent, Color.white, 0.12f));
            _add.RegisterCallback<PointerLeaveEvent>(_ => _add.style.backgroundColor = EHTheme.Accent);
            footer.Add(_add);
            root.Add(footer);
            Refresh();
        }

        /// <summary>Window height = content height (kept on screen).</summary>
        void FitHeight(VisualElement content)
        {
            float h = content.layout.height;
            if (float.IsNaN(h) || h <= 0f) return;
            h = Mathf.Ceil(h);
            var p = position;
            if (_placed && Mathf.Abs(p.height - h) < 1f) return;
            _placed = true;
            // always beside Edit Style, bottoms lined up (the window can report (0, 0) early on, so never from itself)
            position = new Rect(Beside(h), new Vector2(Width, h));
        }

        void CancelPopup()
        {
            _closing = true;
            Close();
            if (_owner != null) _owner.Focus();
        }

        bool CanAdd => _sets.Count > 0 && ((_useName && !string.IsNullOrWhiteSpace(_nameWord)) || (_useComps && _compOn.Count > 0));

        void Refresh() => _add?.SetEnabled(CanAdd);

        void Add()
        {
            if (!CanAdd) return;
            var rules = EHRules.instance;
            string name = string.IsNullOrWhiteSpace(_ruleName) ? _nameWord : _ruleName.Trim();
            string names = _useName ? _nameWord : "";
            string comps = _useComps ? string.Join(", ", _comps.Where(c => _compOn.Contains(c))) : "";
            StyleRule shown = null;
            foreach (var group in new[] { RuleGroup.Naming, RuleGroup.Component, RuleGroup.Custom })
            {
                if (!_sets.Contains(group)) continue;
                var rule = new StyleRule
                {
                    id = Guid.NewGuid().ToString("N"),
                    group = group,
                    name = name,
                    names = names,
                    components = comps,
                    style = _look.Clone(),
                    paletteSlot = EHStyleWindow.PaletteSlotOf(_look.color),
                    paletteSlot2 = EHStyleWindow.PaletteSlotOf(_look.color2),
                };
                // top of the list: it shows on these objects right away (the top rule wins)
                rules.ListOf(group).Insert(0, rule);
                if (shown == null || group == rules.activeSet) shown = rule;
            }
            // the objects' own look gives way to the rule only when the rule actually shows (set in use);
            // added only to other sets, the objects keep their look until one of those sets is used
            bool shows = _sets.Contains(rules.activeSet);
            if (_owner != null) _owner.FinishWithRule(shows);
            else if (shows) EHStore.Clear(_targets);
            EHRules.MarkChanged();
            _closing = true;
            Close();
            EHRulesWindow.Open(shown);
        }

        /// <summary>
        /// Closed with the window's X: give the focus back to Edit Style, so it keeps listening
        /// (Esc, a click elsewhere) as if the pop-up had been cancelled.
        /// </summary>
        void OnDestroy()
        {
            if (_closing || _owner == null) return;
            var owner = _owner;
            EditorApplication.delayCall += () => { if (owner != null) owner.Focus(); };
        }

        /// <summary>A click anywhere else closes the pop-up without changing anything.</summary>
        void OnLostFocus()
        {
            if (_closing) return;
            EditorApplication.delayCall += () =>
            {
                if (this == null || _closing) return;
                var f = focusedWindow;
                if (f == null || f == this) return;
                _closing = true;
                Close();
                // back on Edit Style: only the pop-up goes; anywhere else: Edit Style closes as well
                if (_owner != null && f != _owner) _owner.CloseFromPopup();
            };
        }

        // ------------------------------------------------------------------ pieces

        static Label SpacedCaption(string text)
        {
            var l = Caption(text);
            l.style.marginTop = 10;
            return l;
        }

        static Label Caption(string text)
        {
            var l = new Label(text);
            l.style.color = EHTheme.Dim;
            l.style.fontSize = 10;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.marginBottom = 4;
            l.style.paddingLeft = 0;
            return l;
        }

        /// <summary>Checkbox title with a row of chips under it (dimmed while unchecked).</summary>
        static VisualElement Condition(string title, string hint, bool on, Action<bool> set, out VisualElement chips)
        {
            var box = new VisualElement();
            box.style.backgroundColor = EHTheme.Card;
            box.style.paddingLeft = 8; box.style.paddingRight = 8; box.style.paddingTop = 6; box.style.paddingBottom = 6;
            box.style.flexShrink = 0;
            MemoUI.Radius(box, 7);
            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.alignItems = Align.Center;
            var check = new CheckBox(on);
            check.style.marginRight = 6;
            head.Add(check);
            var t = new Label(title);
            t.style.color = EHTheme.Text;
            t.style.fontSize = 12;
            t.style.unityFontStyleAndWeight = FontStyle.Bold;
            head.Add(t);
            if (hint != null)
            {
                var h = new Label("  " + hint);
                h.style.color = EHTheme.Dim;
                h.style.fontSize = 10;
                head.Add(h);
            }
            box.Add(head);
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.marginTop = 5;
            row.style.marginBottom = 2; // chips keep a little room above the box's edge
            row.style.paddingLeft = 20;
            box.Add(row);
            chips = row;
            Action paint = () => row.style.opacity = check.Value ? 1f : 0.35f;
            paint();
            check.Changed += v => { set(v); paint(); };
            // the whole title line switches it
            head.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) check.Value = !check.Value; });
            head.RegisterCallback<PointerEnterEvent>(_ => check.Hover(true));
            head.RegisterCallback<PointerLeaveEvent>(_ => check.Hover(false));
            return box;
        }

        /// <summary>
        /// Chip like the Edit Rule window's. Clickable ones read as a choice: "✓ Name" (beige, picked) or
        /// "+ Name" (dashed-looking outline, left out); they light up under the pointer.
        /// </summary>
        static Label Chip(string text, bool on, Action click)
        {
            var c = new Label(text) { userData = text };
            c.style.fontSize = 11;
            c.style.unityFontStyleAndWeight = FontStyle.Bold;
            c.style.height = 20;
            c.style.paddingLeft = 8; c.style.paddingRight = 9;
            c.style.marginRight = 4; c.style.marginBottom = 4;
            c.style.unityTextAlign = TextAnchor.MiddleCenter;
            MemoUI.Radius(c, 10);
            if (click != null)
            {
                c.tooltip = "Click to use / leave out";
                c.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) click(); });
                c.RegisterCallback<PointerEnterEvent>(_ => c.style.opacity = 0.85f);
                c.RegisterCallback<PointerLeaveEvent>(_ => c.style.opacity = 1f);
                PaintChip(c, on);
            }
            else
            {
                c.style.backgroundColor = EHTheme.Accent;
                c.style.color = EHTheme.AccentText;
            }
            return c;
        }

        static void PaintChip(Label c, bool on)
        {
            var name = (string)c.userData;
            c.text = (on ? "✓ " : "+ ") + name;
            c.style.backgroundColor = on ? EHTheme.Accent : Color.clear;
            c.style.color = on ? EHTheme.AccentText : EHTheme.Text;
            MemoUI.Border(c, on ? Color.clear : EHDraw.WithAlpha(EHTheme.Accent, 0.55f), on ? 0f : 1f);
        }

        /// <summary>Set button: its name, and "now using" under the set in use.</summary>
        static VisualElement SetButton(string text, bool inUse)
        {
            var b = new VisualElement();
            b.style.flexGrow = 1;
            b.style.flexBasis = 0;
            b.style.height = 36;
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            MemoUI.Radius(b, 7);
            var t = new Label(text) { pickingMode = PickingMode.Ignore, name = "title" };
            t.style.fontSize = 11;
            t.style.unityFontStyleAndWeight = FontStyle.Bold;
            t.style.paddingTop = 0; t.style.paddingBottom = 0;
            b.Add(t);
            if (inUse)
            {
                var u = new Label("* now using") { pickingMode = PickingMode.Ignore, name = "note" };
                u.style.fontSize = 9;
                u.style.paddingTop = 0; u.style.paddingBottom = 0; u.style.marginTop = -1;
                b.Add(u);
            }
            return b;
        }

        static void PaintSetButton(VisualElement b, bool on)
        {
            b.style.backgroundColor = on ? EHTheme.Accent : EHTheme.Card;
            var t = b.Q<Label>("title");
            if (t != null) t.style.color = on ? EHTheme.AccentText : EHTheme.Text;
            var n = b.Q<Label>("note");
            if (n != null) n.style.color = on ? EHDraw.WithAlpha(EHTheme.AccentText, 0.75f) : EHTheme.Point;
        }

    }

    /// <summary>
    /// Checkbox that reads clearly when off: a bright outlined square (beige under the pointer);
    /// on: filled beige with a ✓.
    /// </summary>
    class CheckBox : VisualElement
    {
        readonly Label _mark;
        bool _value, _hover;
        public event Action<bool> Changed;

        public CheckBox(bool on)
        {
            _value = on;
            pickingMode = PickingMode.Ignore; // the title line handles the click
            style.width = 16; style.height = 16;
            style.flexShrink = 0;
            style.alignItems = Align.Center;
            style.justifyContent = Justify.Center;
            MemoUI.Radius(this, 4);
            _mark = new Label("✓") { pickingMode = PickingMode.Ignore };
            _mark.style.fontSize = 12;
            _mark.style.unityFontStyleAndWeight = FontStyle.Bold;
            _mark.style.paddingLeft = 0; _mark.style.paddingRight = 0; _mark.style.paddingTop = 0; _mark.style.paddingBottom = 0;
            _mark.style.marginTop = -1;
            _mark.style.color = EHTheme.AccentText;
            Add(_mark);
            Paint();
        }

        public bool Value
        {
            get => _value;
            set
            {
                if (_value == value) return;
                _value = value;
                Paint();
                Changed?.Invoke(value);
            }
        }

        public void Hover(bool on) { _hover = on; Paint(); }

        void Paint()
        {
            style.backgroundColor = _value ? EHTheme.Accent : (_hover ? EHDraw.WithAlpha(EHTheme.Accent, 0.15f) : Color.clear);
            var edge = _value ? EHTheme.Accent : (_hover ? EHTheme.Accent : EHDraw.WithAlpha(EHTheme.Text, 0.6f));
            MemoUI.Border(this, edge, 1.5f);
            _mark.style.display = _value ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
#endif
