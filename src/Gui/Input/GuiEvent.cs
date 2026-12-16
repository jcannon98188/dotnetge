using DotNetGE.Ecs;

namespace DotNetGE.Gui;

/// <summary>What a <see cref="GuiEvent"/> reports (ADR 0012). The GUI has no callbacks: every interaction is one of these in the Frame's event list.</summary>
[UnstableApi]
public enum GuiEventKind : byte
{
    /// <summary>A Button (or another activatable node) was pressed and released on itself, or activated by the keyboard or a gamepad while it had Focus.</summary>
    Clicked = 0,

    /// <summary>The <see cref="GuiValue.Value"/> of a Toggle or Slider changed; <see cref="GuiEvent.Value"/> is the new value.</summary>
    ValueChanged = 1,

    /// <summary>A Text Input committed its text. Reserved for the text-editing model of ADR 0026; the router does not send it yet.</summary>
    TextCommitted = 2,

    /// <summary>Focus moved: <see cref="GuiEvent.Node"/> is the node that has it now (null when it was cleared) and <see cref="GuiEvent.Previous"/> the one that had it.</summary>
    FocusChanged = 3,

    /// <summary>A Text Input refused input (ADR 0026). Reserved with <see cref="TextCommitted"/>; the router does not send it yet.</summary>
    InputRejected = 4,

    /// <summary>A <see cref="GuiTween"/> on <see cref="GuiEvent.Node"/> ended and removed itself; <see cref="GuiEvent.Value"/> is the X of its end value. Sent in the Update Phase of the Frame in which it ended.</summary>
    TweenFinished = 5,
}

/// <summary>One GUI Event of a Frame (ADR 0012): what happened, to which node, with that node's author id so a Game need not hold Entities.</summary>
[UnstableApi]
public readonly struct GuiEvent
{
    /// <summary>Creates an event.</summary>
    public GuiEvent(GuiEventKind kind, Entity node, int id, float value = 0f, Entity previous = default)
    {
        Kind = kind;
        Node = node;
        Id = id;
        Value = value;
        Previous = previous;
    }

    /// <summary>What happened.</summary>
    public GuiEventKind Kind { get; }

    /// <summary>The node it happened to.</summary>
    public Entity Node { get; }

    /// <summary>The author id of <see cref="Node"/> (<see cref="GuiNode.Id"/>), or 0 when there is no node.</summary>
    public int Id { get; }

    /// <summary>The new value of a <see cref="GuiEventKind.ValueChanged"/>; 0 otherwise.</summary>
    public float Value { get; }

    /// <summary>The node that had Focus before a <see cref="GuiEventKind.FocusChanged"/>; null otherwise.</summary>
    public Entity Previous { get; }
}
