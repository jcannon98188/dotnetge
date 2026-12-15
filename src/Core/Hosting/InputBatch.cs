using System;
using System.Runtime.InteropServices;

namespace DotNetGE.Hosting;

/// <summary>
/// The platform-neutral, ordered list of input and lifecycle events a Platform Layer gathers since the last Frame and delivers to the Game together
/// (ADR 0016): fixed-size <see cref="InputEvent"/> records in arrival order plus one UTF-16 text arena the text events point into.
/// The Input Batch is never altered after it is handed over. Append-only.
/// </summary>
[UnstableApi]
public readonly struct InputBatch
{
    /// <summary>A batch with no events.</summary>
    public static InputBatch Empty => default;

    /// <summary>Creates a batch over <paramref name="events"/> and <paramref name="textArena"/>. The batch does not copy them.</summary>
    public InputBatch(ReadOnlyMemory<InputEvent> events, ReadOnlyMemory<char> textArena = default)
    {
        Events = events;
        TextArena = textArena;
    }

    /// <summary>The events in arrival order.</summary>
    public ReadOnlyMemory<InputEvent> Events { get; }

    /// <summary>The text the <see cref="InputEventKind.Text"/> events refer to.</summary>
    public ReadOnlyMemory<char> TextArena { get; }

    /// <summary>The text of a <see cref="InputEventKind.Text"/> event: <see cref="InputEvent.A"/> is the offset into the arena and <see cref="InputEvent.B"/> its length in UTF-16 units.</summary>
    public ReadOnlySpan<char> TextOf(in InputEvent inputEvent) => TextArena.Span.Slice(inputEvent.A, inputEvent.B);
}

/// <summary>
/// One fixed-size, blittable input or lifecycle record (ADR 0016): its kind, a timestamp from the layer's clock and a payload of four integers whose
/// meaning depends on the kind (see <see cref="InputEventKind"/>). A Game ignores kinds it does not know.
/// </summary>
[UnstableApi]
[StructLayout(LayoutKind.Sequential)]
public readonly struct InputEvent
{
    /// <summary>Creates an event.</summary>
    public InputEvent(InputEventKind kind, TimeSpan timestamp, int a = 0, int b = 0, int c = 0, int d = 0)
    {
        Kind = kind;
        TimestampTicks = timestamp.Ticks;
        A = a;
        B = b;
        C = c;
        D = d;
    }

    /// <summary>What happened.</summary>
    public InputEventKind Kind { get; }

    /// <summary>The time the layer observed it, as <see cref="TimeSpan.Ticks"/> of the layer's clock.</summary>
    public long TimestampTicks { get; }

    /// <summary>The time the layer observed it.</summary>
    public TimeSpan Timestamp => TimeSpan.FromTicks(TimestampTicks);

    /// <summary>First payload word.</summary>
    public int A { get; }

    /// <summary>Second payload word.</summary>
    public int B { get; }

    /// <summary>Third payload word.</summary>
    public int C { get; }

    /// <summary>Fourth payload word.</summary>
    public int D { get; }
}

/// <summary>The kinds of <see cref="InputEvent"/>. Append-only; the payload words are described per kind.</summary>
[UnstableApi]
public enum InputEventKind
{
    /// <summary>Not an event; a zeroed record.</summary>
    None = 0,

    /// <summary>A key went down. <c>A</c> is the physical scancode, <c>B</c> the layout-dependent logical key.</summary>
    KeyDown = 1,

    /// <summary>A key went up. Same payload as <see cref="KeyDown"/>.</summary>
    KeyUp = 2,

    /// <summary>Committed text. <c>A</c> is the offset into the batch's text arena and <c>B</c> the length.</summary>
    Text = 3,

    /// <summary>The pointer moved. <c>A</c> and <c>B</c> are X and Y in physical Surface pixels, Y down.</summary>
    PointerMove = 4,

    /// <summary>A pointer button went down. <c>A</c> is the button, <c>B</c> and <c>C</c> are X and Y.</summary>
    PointerDown = 5,

    /// <summary>A pointer button went up. Same payload as <see cref="PointerDown"/>.</summary>
    PointerUp = 6,

    /// <summary>The window gained focus.</summary>
    FocusGained = 7,

    /// <summary>The window lost focus.</summary>
    FocusLost = 8,

    /// <summary>The user asked to close the application; the Game decides whether to send a quit Platform Command.</summary>
    QuitRequested = 9,
}
