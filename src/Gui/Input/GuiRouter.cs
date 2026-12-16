using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Input;

namespace DotNetGE.Gui;

/// <summary>
/// Routes a Frame's Input Batch to the GUI trees of one World (ADR 0012, ADR 0031). It runs through <see cref="InputService.GuiRouter"/> before the Game sees any event, hit-tests against the layout of the
/// previous Frame, and marks what the GUI takes in the consumed overlay:
/// a press on an interactive node (enabled or not) is consumed, which hides it and its release from the Game; a release is never consumed here; pointer motion and the touch of a finger the GUI holds are consumed
/// only while the GUI holds that pointer; the wheel is consumed only over a Scroll Area that can scroll; Tab, Enter and Space are consumed only when a node can take them, and so are the arrow keys and the directional pad
/// once a node has Focus (a gamepad has no Tab, so its directional pad also starts navigation). Focus, hover and capture are written to the <see cref="GuiRoot"/> and <see cref="GuiState"/> Components.
/// </summary>
internal sealed class GuiRouter
{
    /// <summary>Logical units one wheel notch scrolls.</summary>
    private const float WheelStep = 40f;

    private const int PadSouth = 0;
    private const int PadUp = 11;
    private const int PadDown = 12;
    private const int PadLeft = 13;
    private const int PadRight = 14;

    private const int MouseFinger = -1;

    private readonly Game _game;
    private readonly World _world;
    private readonly List<GuiEvent> _events;
    private readonly List<Entity> _roots = [];
    private readonly List<Entity> _candidates = [];
    private GuiTreeIndex _tree = null!;
    private float _displayScale = 1f;
    private float _pointerX;
    private float _pointerY;
    private bool _pointerKnown;
    private int _captureFinger = MouseFinger;

    public GuiRouter(Game game, World world, List<GuiEvent> events)
    {
        _game = game;
        _world = world;
        _events = events;
    }

    private enum Direction
    {
        Up,
        Down,
        Left,
        Right,
    }

    public void Route(in InputBatch batch, InputConsumption consumption)
    {
        _events.Clear();
        _tree = GuiTreeIndex.Build(_world);
        var ordered = new List<(int Order, Entity Root)>();
        foreach (var root in _tree.Roots)
        {
            ordered.Add((_world.Get<GuiRoot>(root).Order, root));
        }

        ordered.Sort((a, b) =>
        {
            var order = b.Order.CompareTo(a.Order);
            return order != 0 ? order : b.Root.Index.CompareTo(a.Root.Index);
        });
        _roots.Clear();
        foreach (var (_, root) in ordered)
        {
            _roots.Add(root);
        }

        var scale = _game.Services.Get<PlatformService>().Request.Surface.DisplayScale;
        _displayScale = scale > 0f ? scale : 1f;
        Validate();
        var events = batch.Events.Span;
        for (var i = 0; i < events.Length; i++)
        {
            if (Handle(in events[i]))
            {
                consumption.Consume(i);
            }
        }

        RefreshHover();
    }

    private bool Handle(in InputEvent e)
    {
        switch (e.Kind)
        {
            case InputEventKind.PointerMove:
                _pointerX = e.A;
                _pointerY = e.B;
                _pointerKnown = true;
                return Drag(MouseFinger, e.A, e.B);
            case InputEventKind.PointerDown:
                _pointerX = e.B;
                _pointerY = e.C;
                _pointerKnown = true;
                return Press(e.B, e.C, MouseFinger, e.A == 0);
            case InputEventKind.PointerUp:
                _pointerX = e.B;
                _pointerY = e.C;
                _pointerKnown = true;
                if (e.A == 0)
                {
                    Release(MouseFinger, e.B, e.C);
                }

                return false;
            case InputEventKind.Wheel:
                return Wheel(e.A, e.B, e.C, e.D);
            case InputEventKind.TouchDown:
                return Press(e.B, e.C, e.A, primary: true);
            case InputEventKind.TouchMove:
                return Drag(e.A, e.B, e.C);
            case InputEventKind.TouchUp:
                Release(e.A, e.B, e.C);
                return false;
            case InputEventKind.TouchCancel:
                Cancel(e.A);
                return false;
            case InputEventKind.FocusLost:
                Cancel(_captureFinger);
                return false;
            case InputEventKind.KeyDown:
                return Key(e.A, e.C, (e.D & 1) != 0);
            case InputEventKind.GamepadButtonDown:
                return Pad(e.B);
            default:
                return false;
        }
    }

    // ---- state kept in Components ----

    private bool IsLive(Entity node) => !node.IsNull && _tree.Nodes.ContainsKey(node);

    private bool IsEnabled(Entity node) => (_tree.Nodes[node].Node.Flags & (GuiNodeFlags.Hidden | GuiNodeFlags.Disabled)) == 0;

    private void SetFlag(Entity node, GuiStateFlags flag, bool on)
    {
        if (!IsLive(node))
        {
            return;
        }

        ref var state = ref _world.Get<GuiState>(node);
        state.Flags = on ? state.Flags | flag : state.Flags & ~flag;
    }

    private void Validate()
    {
        foreach (var root in _roots)
        {
            var data = _world.Get<GuiRoot>(root);
            if (!data.Focus.IsNull && !IsFocusable(data.Focus))
            {
                SetFocus(root, default);
            }

            if (!data.Capture.IsNull && !(IsLive(data.Capture) && IsEnabled(data.Capture) && !IsEmpty(data.Capture)))
            {
                ClearCapture(root);
            }

            if (!data.Hover.IsNull && !IsLive(data.Hover))
            {
                _world.Get<GuiRoot>(root).Hover = default;
            }
        }
    }

    private bool IsEmpty(Entity node)
    {
        var rect = _world.Get<GuiRect>(node);
        return rect.Width <= 0f || rect.Height <= 0f;
    }

    private void SetFocus(Entity root, Entity node)
    {
        ref var data = ref _world.Get<GuiRoot>(root);
        var old = data.Focus;
        if (old == node)
        {
            return;
        }

        SetFlag(old, GuiStateFlags.Focused, false);
        SetFlag(node, GuiStateFlags.Focused, true);
        data.Focus = node;
        _events.Add(new GuiEvent(GuiEventKind.FocusChanged, node, node.IsNull ? 0 : _tree.Nodes[node].Node.Id, 0f, old));
    }

    private void ClearCapture(Entity root)
    {
        ref var data = ref _world.Get<GuiRoot>(root);
        SetFlag(data.Capture, GuiStateFlags.Pressed, false);
        data.Capture = default;
        _captureFinger = MouseFinger;
    }

    private void RefreshHover()
    {
        var hit = default(Entity);
        var hitRoot = default(Entity);
        if (_pointerKnown)
        {
            hit = HitTest(_pointerX, _pointerY, out hitRoot);
        }

        var anyCapture = false;
        foreach (var root in _roots)
        {
            ref var data = ref _world.Get<GuiRoot>(root);
            anyCapture |= !data.Capture.IsNull;
            var want = root == hitRoot && !hit.IsNull && IsEnabled(hit) ? hit : default;
            if (data.Hover == want)
            {
                continue;
            }

            SetFlag(data.Hover, GuiStateFlags.Hovered, false);
            SetFlag(want, GuiStateFlags.Hovered, true);
            data.Hover = want;
        }

        _game.Input.PointerOverGui = !hit.IsNull || anyCapture;
    }

    // ---- hit testing ----

    private static bool IsInteractive(GuiNode node) =>
        node.Role is GuiRole.Button or GuiRole.Toggle or GuiRole.Slider or GuiRole.TextInput or GuiRole.ScrollArea || (node.Flags & GuiNodeFlags.Focusable) != 0;

    private static bool IsFocusableNode(GuiNode node) =>
        (node.Flags & (GuiNodeFlags.Hidden | GuiNodeFlags.Disabled)) == 0
        && (node.Role is GuiRole.Button or GuiRole.Toggle or GuiRole.Slider or GuiRole.TextInput || (node.Flags & GuiNodeFlags.Focusable) != 0);

    private bool IsFocusable(Entity node) => IsLive(node) && IsFocusableNode(_tree.Nodes[node].Node) && !IsEmpty(node);

    /// <summary>The topmost interactive node at the physical pixel (<paramref name="px"/>, <paramref name="py"/>), or null; <paramref name="root"/> is the GUI Root it belongs to.</summary>
    private Entity HitTest(float px, float py, out Entity root)
    {
        foreach (var candidate in _roots)
        {
            var scale = _world.Get<GuiRoot>(candidate).Scale;
            var factor = _displayScale * (scale > 0f ? scale : 1f);
            var hit = Hit(candidate, px / factor, py / factor);
            if (!hit.IsNull)
            {
                root = candidate;
                return hit;
            }
        }

        root = default;
        return default;
    }

    private Entity Hit(Entity node, float x, float y)
    {
        var info = _tree.Nodes[node].Node;
        if ((info.Flags & GuiNodeFlags.Hidden) != 0)
        {
            return default;
        }

        var rect = _world.Get<GuiRect>(node);
        var inside = rect.Contains(x, y);
        if (info.Role == GuiRole.ScrollArea && !inside)
        {
            // A Scroll Area clips its content, so nothing below it is reachable outside it.
            return default;
        }

        var children = _tree.ChildrenOf(node);
        for (var i = children.Count - 1; i >= 0; i--)
        {
            var hit = Hit(children[i], x, y);
            if (!hit.IsNull)
            {
                return hit;
            }
        }

        return inside && IsInteractive(info) ? node : default;
    }

    // ---- pointer ----

    private bool Press(float x, float y, int finger, bool primary)
    {
        var hit = HitTest(x, y, out var root);
        if (hit.IsNull)
        {
            return false;
        }

        var info = _tree.Nodes[hit].Node;
        if (!primary || (info.Flags & GuiNodeFlags.Disabled) != 0 || info.Role == GuiRole.ScrollArea || HasCapture())
        {
            return true;
        }

        ref var data = ref _world.Get<GuiRoot>(root);
        data.Capture = hit;
        _captureFinger = finger;
        SetFlag(hit, GuiStateFlags.Pressed, true);
        if (info.Role == GuiRole.TextInput)
        {
            SetFocus(root, hit);
        }
        else if (info.Role == GuiRole.Slider)
        {
            SlideTo(hit, x, root);
        }

        return true;
    }

    private bool HasCapture()
    {
        foreach (var root in _roots)
        {
            if (!_world.Get<GuiRoot>(root).Capture.IsNull)
            {
                return true;
            }
        }

        return false;
    }

    private bool CapturedBy(int finger, out Entity root, out Entity node)
    {
        foreach (var candidate in _roots)
        {
            node = _world.Get<GuiRoot>(candidate).Capture;
            if (!node.IsNull && _captureFinger == finger)
            {
                root = candidate;
                return true;
            }
        }

        root = default;
        node = default;
        return false;
    }

    private bool Drag(int finger, float x, float y)
    {
        if (!CapturedBy(finger, out var root, out var node))
        {
            return false;
        }

        SetFlag(node, GuiStateFlags.Pressed, HitTest(x, y, out _) == node);
        if (_tree.Nodes[node].Node.Role == GuiRole.Slider)
        {
            SlideTo(node, x, root);
        }

        return true;
    }

    private void Release(int finger, float x, float y)
    {
        if (!CapturedBy(finger, out var root, out var node))
        {
            return;
        }

        ClearCapture(root);
        if (HitTest(x, y, out _) == node && IsEnabled(node))
        {
            Activate(node);
        }
    }

    private void Cancel(int finger)
    {
        if (CapturedBy(finger, out var root, out _))
        {
            ClearCapture(root);
        }
    }

    private bool Wheel(int thousandthsX, int thousandthsY, int x, int y)
    {
        var node = HitTest(x, y, out _);
        while (IsLive(node))
        {
            var info = _tree.Nodes[node].Node;
            if (info.Role == GuiRole.ScrollArea && IsEnabled(node) && _world.Has<GuiScroll>(node))
            {
                var rect = _world.Get<GuiRect>(node);
                ref var scroll = ref _world.Get<GuiScroll>(node);
                var maxX = Math.Max(0f, scroll.ContentWidth - rect.Width);
                var maxY = Math.Max(0f, scroll.ContentHeight - rect.Height);
                if (maxX > 0f || maxY > 0f)
                {
                    scroll.X = Math.Clamp(scroll.X - (thousandthsX / 1000f * WheelStep), 0f, maxX);
                    scroll.Y = Math.Clamp(scroll.Y - (thousandthsY / 1000f * WheelStep), 0f, maxY);
                    return true;
                }
            }

            node = info.Parent;
        }

        return false;
    }

    // ---- values and activation ----

    private static bool Differs(float a, float b) => a.CompareTo(b) != 0;

    private void SetValue(Entity node, float value)
    {
        if (!_world.Has<GuiValue>(node))
        {
            return;
        }

        ref var data = ref _world.Get<GuiValue>(node);
        value = Math.Clamp(value, data.Min, data.Max);
        if (!Differs(value, data.Value))
        {
            return;
        }

        data.Value = value;
        _events.Add(new GuiEvent(GuiEventKind.ValueChanged, node, _tree.Nodes[node].Node.Id, value));
    }

    /// <summary>Sets a Slider from a physical pointer x: the track is the node's rectangle.</summary>
    private void SlideTo(Entity node, float physicalX, Entity root)
    {
        if (!_world.Has<GuiValue>(node))
        {
            return;
        }

        var scale = _world.Get<GuiRoot>(root).Scale;
        var x = physicalX / (_displayScale * (scale > 0f ? scale : 1f));
        var rect = _world.Get<GuiRect>(node);
        var data = _world.Get<GuiValue>(node);
        var fraction = rect.Width > 0f ? Math.Clamp((x - rect.X) / rect.Width, 0f, 1f) : 0f;
        var value = data.Min + (fraction * (data.Max - data.Min));
        if (data.Step > 0f)
        {
            value = data.Min + (MathF.Round((value - data.Min) / data.Step) * data.Step);
        }

        SetValue(node, value);
    }

    private void Nudge(Entity node, int direction)
    {
        if (!_world.Has<GuiValue>(node))
        {
            return;
        }

        var data = _world.Get<GuiValue>(node);
        var step = data.Step > 0f ? data.Step : (data.Max - data.Min) / 20f;
        SetValue(node, data.Value + (direction * step));
    }

    private void Activate(Entity node)
    {
        var info = _tree.Nodes[node].Node;
        switch (info.Role)
        {
            case GuiRole.Toggle:
                if (_world.Has<GuiValue>(node))
                {
                    var data = _world.Get<GuiValue>(node);
                    SetValue(node, data.Value >= data.Max ? data.Min : data.Max);
                }

                break;
            case GuiRole.Slider:
            case GuiRole.TextInput:
            case GuiRole.ScrollArea:
            case GuiRole.ProgressBar:
                break;
            default:
                _events.Add(new GuiEvent(GuiEventKind.Clicked, node, info.Id));
                break;
        }
    }

    // ---- focus ----

    /// <summary>The root that owns navigation: the highest one with a node that can take Focus. Fills <see cref="_candidates"/> with those nodes in draw order.</summary>
    private bool ActiveRoot(out Entity active)
    {
        foreach (var root in _roots)
        {
            _candidates.Clear();
            Focusables(root);
            if (_candidates.Count > 0)
            {
                active = root;
                return true;
            }
        }

        active = default;
        return false;
    }

    private void Focusables(Entity node)
    {
        var info = _tree.Nodes[node].Node;
        if ((info.Flags & GuiNodeFlags.Hidden) != 0)
        {
            return;
        }

        if (IsFocusableNode(info) && !IsEmpty(node))
        {
            _candidates.Add(node);
        }

        foreach (var child in _tree.ChildrenOf(node))
        {
            Focusables(child);
        }
    }

    private bool Key(int scancode, int modifiers, bool repeat)
    {
        switch (scancode)
        {
            case Keys.Tab:
                return Tab((modifiers & (int)KeyModifiers.Shift) != 0);
            case Keys.Enter:
            case Keys.Space:
                return ActivateFocused(repeat);
            case Keys.Up:
                return Move(Direction.Up, startIfNone: false);
            case Keys.Down:
                return Move(Direction.Down, startIfNone: false);
            case Keys.Left:
                return Move(Direction.Left, startIfNone: false);
            case Keys.Right:
                return Move(Direction.Right, startIfNone: false);
            default:
                return false;
        }
    }

    private bool Pad(int button)
    {
        switch (button)
        {
            case PadSouth:
                return ActivateFocused(repeat: false);
            case PadUp:
                return Move(Direction.Up, startIfNone: true);
            case PadDown:
                return Move(Direction.Down, startIfNone: true);
            case PadLeft:
                return Move(Direction.Left, startIfNone: true);
            case PadRight:
                return Move(Direction.Right, startIfNone: true);
            default:
                return false;
        }
    }

    private bool Tab(bool backwards)
    {
        if (!ActiveRoot(out var root))
        {
            return false;
        }

        var index = _candidates.IndexOf(_world.Get<GuiRoot>(root).Focus);
        var count = _candidates.Count;
        var next = index < 0 ? (backwards ? count - 1 : 0) : (index + (backwards ? count - 1 : 1)) % count;
        SetFocus(root, _candidates[next]);
        return true;
    }

    private bool ActivateFocused(bool repeat)
    {
        if (!ActiveRoot(out var root))
        {
            return false;
        }

        var focus = _world.Get<GuiRoot>(root).Focus;
        if (!_candidates.Contains(focus))
        {
            return false;
        }

        if (!repeat)
        {
            Activate(focus);
        }

        return true;
    }

    private bool Move(Direction direction, bool startIfNone)
    {
        if (!ActiveRoot(out var root))
        {
            return false;
        }

        var focus = _world.Get<GuiRoot>(root).Focus;
        if (!_candidates.Contains(focus))
        {
            if (!startIfNone)
            {
                return false;
            }

            SetFocus(root, _candidates[0]);
            return true;
        }

        if (direction is Direction.Left or Direction.Right && _tree.Nodes[focus].Node.Role == GuiRole.Slider)
        {
            Nudge(focus, direction == Direction.Right ? 1 : -1);
            return true;
        }

        var from = _world.Get<GuiRect>(focus);
        var fromX = from.X + (from.Width / 2f);
        var fromY = from.Y + (from.Height / 2f);
        var best = default(Entity);
        var bestScore = float.MaxValue;
        foreach (var candidate in _candidates)
        {
            if (candidate == focus)
            {
                continue;
            }

            var rect = _world.Get<GuiRect>(candidate);
            var dx = rect.X + (rect.Width / 2f) - fromX;
            var dy = rect.Y + (rect.Height / 2f) - fromY;
            var (along, across) = direction switch
            {
                Direction.Up => (-dy, MathF.Abs(dx)),
                Direction.Down => (dy, MathF.Abs(dx)),
                Direction.Left => (-dx, MathF.Abs(dy)),
                _ => (dx, MathF.Abs(dy)),
            };
            if (along <= 0f)
            {
                continue;
            }

            var score = along + (2f * across);
            if (score < bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        if (!best.IsNull)
        {
            SetFocus(root, best);
        }

        return true;
    }
}
