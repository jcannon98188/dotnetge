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

    /// <summary>Creates a batch over <paramref name="events"/>, <paramref name="textArena"/> and <paramref name="dataArena"/>. The batch does not copy them.</summary>
    public InputBatch(ReadOnlyMemory<InputEvent> events, ReadOnlyMemory<char> textArena = default, ReadOnlyMemory<byte> dataArena = default)
    {
        Events = events;
        TextArena = textArena;
        DataArena = dataArena;
    }

    /// <summary>The bytes the <see cref="InputEventKind.StorageReadCompleted"/> events refer to.</summary>
    public ReadOnlyMemory<byte> DataArena { get; }

    /// <summary>The bytes of a <see cref="InputEventKind.StorageReadCompleted"/> event: <see cref="InputEvent.C"/> is the offset into the data arena and <see cref="InputEvent.D"/> the length.</summary>
    public ReadOnlySpan<byte> DataOf(in InputEvent inputEvent) => DataArena.Span.Slice(inputEvent.C, inputEvent.D);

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

    /// <summary>
    /// A key went down. <c>A</c> is the physical scancode (USB HID usage), <c>B</c> the layout-dependent logical key, <c>C</c> the modifiers held (a
    /// <see cref="KeyModifiers"/> mask) and <c>D</c> flags: bit 0 is set when the event is a key repeat.
    /// </summary>
    KeyDown = 1,

    /// <summary>A key went up. Same payload as <see cref="KeyDown"/> (the repeat flag is never set).</summary>
    KeyUp = 2,

    /// <summary>Committed text. <c>A</c> is the offset into the batch's text arena and <c>B</c> the length.</summary>
    Text = 3,

    /// <summary>The pointer moved. <c>A</c> and <c>B</c> are X and Y in physical Surface pixels, Y down.</summary>
    PointerMove = 4,

    /// <summary>
    /// A pointer button went down. <c>A</c> is the button (0 primary, 1 middle, 2 secondary, 3 back, 4 forward: the DOM numbering), <c>B</c> and <c>C</c> are X
    /// and Y, and <c>D</c> is the click count the platform reports (1 for a single click, 2 for a double click; zero when it does not say).
    /// </summary>
    PointerDown = 5,

    /// <summary>A pointer button went up. Same payload as <see cref="PointerDown"/>.</summary>
    PointerUp = 6,

    /// <summary>The window gained focus.</summary>
    FocusGained = 7,

    /// <summary>The window lost focus.</summary>
    FocusLost = 8,

    /// <summary>The user asked to close the application; the Game decides whether to send a quit Platform Command.</summary>
    QuitRequested = 9,

    /// <summary>The application is running again after a <see cref="LifecycleState.Suspending"/> Frame. Delivered in the first Frame after the layer resumes.</summary>
    Resumed = 10,

    /// <summary>A Storage write finished. <c>A</c> is the write's id and <c>B</c> a <see cref="StorageStatus"/>. Delivered in a Frame after the one that issued the write.</summary>
    StorageWriteCompleted = 11,

    /// <summary>A Storage read finished. <c>A</c> is the read's id, <c>B</c> a <see cref="StorageStatus"/>, and <c>C</c> and <c>D</c> the offset and length of the bytes in the batch's data arena (zero length unless the status is Ok).</summary>
    StorageReadCompleted = 12,

    /// <summary>
    /// The pointer wheel (or a trackpad's scroll) moved. <c>A</c> and <c>B</c> are the horizontal and vertical movement in thousandths of a notch (a notch is one
    /// click of a wheel; a smooth-scrolling device reports fractions), positive to the right and positive away from the user (scrolling up). <c>C</c> and <c>D</c>
    /// are the pointer's X and Y in physical Surface pixels.
    /// </summary>
    Wheel = 13,

    /// <summary>Relative pointer motion while the pointer is locked (see <see cref="PlatformCommandKind.PointerLock"/>). <c>A</c> and <c>B</c> are the movement in physical pixels, Y down.</summary>
    PointerDelta = 14,

    /// <summary>A gamepad was connected. <c>A</c> is the id the layer gives it while it is connected and <c>B</c> a stable identity of the physical device (zero when the layer cannot tell), so a returning pad is recognised under a new id.</summary>
    GamepadConnected = 15,

    /// <summary>A gamepad was disconnected. <c>A</c> is its id.</summary>
    GamepadDisconnected = 16,

    /// <summary>A gamepad button went down. <c>A</c> is the gamepad's id and <c>B</c> the standard button number (0 is South, then East, West, North, Back, Guide, Start, left stick, right stick, left shoulder, right shoulder, D-pad up, down, left, right).</summary>
    GamepadButtonDown = 17,

    /// <summary>A gamepad button went up. Same payload as <see cref="GamepadButtonDown"/>.</summary>
    GamepadButtonUp = 18,

    /// <summary>A gamepad axis moved. <c>A</c> is the gamepad's id, <c>B</c> the standard axis number (0 left X, 1 left Y, 2 right X, 3 right Y, 4 left trigger, 5 right trigger) and <c>C</c> the position from -32768 to 32767 (triggers 0 to 32767).</summary>
    GamepadAxis = 19,

    /// <summary>A finger touched the screen. <c>A</c> is the finger's id, <c>B</c> and <c>C</c> are X and Y in physical Surface pixels and <c>D</c> the platform's tap count (1 for a first tap, 2 for a second in quick succession, and so on).</summary>
    TouchDown = 20,

    /// <summary>A finger moved. <c>A</c> is the finger's id and <c>B</c> and <c>C</c> are X and Y.</summary>
    TouchMove = 21,

    /// <summary>A finger lifted. Same payload as <see cref="TouchDown"/>.</summary>
    TouchUp = 22,

    /// <summary>The system took a finger's touch away (a palm, a system gesture). <c>A</c> is the finger's id.</summary>
    TouchCancel = 23,

    /// <summary>The platform answered a <see cref="PlatformCommandKind.PointerLock"/> command. <c>A</c> is 1 when the pointer is now locked and 0 when it is not.</summary>
    PointerLockChanged = 24,

    /// <summary>The platform's preferred languages changed while the Game was running (ADR 0024). The Game reads the new list from the Platform Layer's info or ignores the event; a change of the Game's locale is always an explicit request.</summary>
    LocaleChanged = 25,
}

/// <summary>The modifier keys held when a key event happened: the mask in <c>C</c> of <see cref="InputEventKind.KeyDown"/> and <see cref="InputEventKind.KeyUp"/>.</summary>
[UnstableApi]
[Flags]
public enum KeyModifiers
{
    /// <summary>No modifier is held.</summary>
    None = 0,

    /// <summary>Either Shift key.</summary>
    Shift = 1,

    /// <summary>Either Control key.</summary>
    Control = 2,

    /// <summary>Either Alt (Option) key.</summary>
    Alt = 4,

    /// <summary>Either Meta key (the Windows key, the Command key, the Super key).</summary>
    Meta = 8,
}
