using System;
using System.Collections.Generic;

namespace DotNetGE.Input;

/// <summary>The built-in Gestures (ADR 0031). There is no recogniser SPI in V1.</summary>
[UnstableApi]
public enum GestureKind
{
    /// <summary>A second tap or click in quick succession, by the platform's own click count; one event, <see cref="GesturePhase.Instant"/>.</summary>
    DoubleTap = 1,

    /// <summary>A contact held in place for <see cref="GestureSettings.LongPressDuration"/>; one event, <see cref="GesturePhase.Instant"/>.</summary>
    LongPress = 2,

    /// <summary>One contact moving farther than <see cref="GestureSettings.DragThresholdMm"/>.</summary>
    Drag = 3,

    /// <summary>Two fingers moving apart or together by more than <see cref="GestureSettings.PinchThresholdMm"/>.</summary>
    Pinch = 4,

    /// <summary>Two fingers turning around each other by more than <see cref="GestureSettings.RotateThresholdDegrees"/>.</summary>
    Rotate = 5,

    /// <summary>Two fingers moving together farther than <see cref="GestureSettings.TwoFingerPanThresholdMm"/>.</summary>
    TwoFingerPan = 6,
}

/// <summary>Where a Gesture is in its life.</summary>
[UnstableApi]
public enum GesturePhase
{
    /// <summary>A Gesture with no duration: it happened.</summary>
    Instant = 0,

    /// <summary>The Gesture has just been recognised.</summary>
    Began = 1,

    /// <summary>The Gesture goes on and has moved.</summary>
    Changed = 2,

    /// <summary>The contact lifted and the Gesture is over.</summary>
    Ended = 3,

    /// <summary>The Gesture was cut short (a second finger came down, focus was lost, the system took the touch).</summary>
    Cancelled = 4,
}

/// <summary>
/// One recognised Gesture. Positions are physical Surface pixels; <see cref="TranslationX"/> and <see cref="TranslationY"/> are the total movement since the Gesture began
/// (a drag's from its first press, a pan's of the midpoint between the fingers), <see cref="Scale"/> is the distance between two fingers over their starting distance and
/// <see cref="Rotation"/> the total turn in radians, positive clockwise on a Y-down Surface.
/// </summary>
[UnstableApi]
public readonly struct GestureEvent
{
    /// <summary>Creates a Gesture event.</summary>
    public GestureEvent(GestureKind kind, GesturePhase phase, long timestampTicks, int pointer, float x, float y, float translationX = 0f, float translationY = 0f, float scale = 1f, float rotation = 0f)
    {
        Kind = kind;
        Phase = phase;
        TimestampTicks = timestampTicks;
        Pointer = pointer;
        X = x;
        Y = y;
        TranslationX = translationX;
        TranslationY = translationY;
        Scale = scale;
        Rotation = rotation;
    }

    /// <summary>Which Gesture.</summary>
    public GestureKind Kind { get; }

    /// <summary>Where it is in its life.</summary>
    public GesturePhase Phase { get; }

    /// <summary>The time on the Platform Layer's clock, in <see cref="TimeSpan.Ticks"/>.</summary>
    public long TimestampTicks { get; }

    /// <summary>The finger's id, -1 for the mouse; for a two-finger Gesture the first of the two fingers.</summary>
    public int Pointer { get; }

    /// <summary>The X of the contact, or of the midpoint of two.</summary>
    public float X { get; }

    /// <summary>The Y of the contact, or of the midpoint of two.</summary>
    public float Y { get; }

    /// <summary>The total movement in X since the Gesture began.</summary>
    public float TranslationX { get; }

    /// <summary>The total movement in Y since the Gesture began.</summary>
    public float TranslationY { get; }

    /// <summary>For a pinch, the distance between the fingers now over the distance when they came down; one otherwise.</summary>
    public float Scale { get; }

    /// <summary>For a rotation, the total turn in radians; zero otherwise.</summary>
    public float Rotation { get; }
}

/// <summary>
/// The thresholds the Gesture recognisers use (ADR 0031, ADR 0033). Distances are in millimetres of the physical display and become pixels with the Surface's
/// <see cref="DotNetGE.Hosting.SurfaceDescription.PhysicalDpi"/>, so a finger has to travel the same distance on a phone as on a tablet.
/// </summary>
[UnstableApi]
public sealed class GestureSettings
{
    /// <summary>The density Gestures are measured at when the Surface does not know its own (<see cref="DotNetGE.Hosting.SurfaceDescription.PhysicalDpi"/> is zero): 96 physical pixels per inch.</summary>
    internal const float FallbackPhysicalDpi = 96f;

    private double _dragThresholdMm = 2.5;
    private double _pinchThresholdMm = 3.0;
    private double _rotateThresholdDegrees = 10.0;
    private double _twoFingerPanThresholdMm = 3.0;
    private TimeSpan _longPressDuration = TimeSpan.FromMilliseconds(500);

    /// <summary>How far one contact must move to be a drag, and to stop being a long press (default 2.5 mm).</summary>
    public double DragThresholdMm
    {
        get => _dragThresholdMm;
        set => _dragThresholdMm = Positive(value);
    }

    /// <summary>How long a contact must stay put to be a long press (default 500 ms).</summary>
    public TimeSpan LongPressDuration
    {
        get => _longPressDuration;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _longPressDuration = value;
        }
    }

    /// <summary>How much the distance between two fingers must change to be a pinch (default 3 mm).</summary>
    public double PinchThresholdMm
    {
        get => _pinchThresholdMm;
        set => _pinchThresholdMm = Positive(value);
    }

    /// <summary>How far two fingers must turn to be a rotation (default 10 degrees).</summary>
    public double RotateThresholdDegrees
    {
        get => _rotateThresholdDegrees;
        set => _rotateThresholdDegrees = Positive(value);
    }

    /// <summary>How far the midpoint of two fingers must move to be a two-finger pan (default 3 mm).</summary>
    public double TwoFingerPanThresholdMm
    {
        get => _twoFingerPanThresholdMm;
        set => _twoFingerPanThresholdMm = Positive(value);
    }

    /// <summary>The number of physical pixels that <paramref name="millimetres"/> of the display are at <paramref name="physicalDpi"/>.</summary>
    public static double ToPixels(double millimetres, double physicalDpi) => millimetres * physicalDpi / 25.4;

    private static double Positive(double value)
    {
        if (!(value > 0.0) || double.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "A threshold is a positive, finite number.");
        }

        return value;
    }
}

/// <summary>Recognises the Gestures from the contacts the Input Service routes to it: a mouse's primary button and the fingers on the screen.</summary>
internal sealed class GestureRecognizer
{
    private readonly GestureSettings _settings;
    private readonly List<GestureEvent> _output;
    private readonly List<Contact> _contacts = [];
    private Pair? _pair;

    public GestureRecognizer(GestureSettings settings, List<GestureEvent> output)
    {
        _settings = settings;
        _output = output;
    }

    /// <summary>The display density the thresholds are converted with, set at the start of every Frame.</summary>
    public double Dpi { get; set; } = 96.0;

    public void Down(int id, long time, int x, int y)
    {
        if (Find(id) is not null)
        {
            return;
        }

        var contact = new Contact(id, time, x, y);
        _contacts.Add(contact);
        if (_contacts.Count == 2)
        {
            StartPair(time);
        }
    }

    public void Move(int id, long time, int x, int y)
    {
        var contact = Find(id);
        if (contact is null)
        {
            return;
        }

        contact.X = x;
        contact.Y = y;
        if (_pair is { } pair && (pair.First == contact || pair.Second == contact))
        {
            UpdatePair(pair, time);
            return;
        }

        if (contact.Suppressed)
        {
            return;
        }

        var tx = x - contact.StartX;
        var ty = y - contact.StartY;
        if (!contact.Dragging)
        {
            var threshold = GestureSettings.ToPixels(_settings.DragThresholdMm, Dpi);
            if (Math.Sqrt((double)tx * tx + (double)ty * ty) < threshold)
            {
                return;
            }

            contact.Dragging = true;
            _output.Add(new GestureEvent(GestureKind.Drag, GesturePhase.Began, time, id, x, y, tx, ty));
            return;
        }

        _output.Add(new GestureEvent(GestureKind.Drag, GesturePhase.Changed, time, id, x, y, tx, ty));
    }

    public void Up(int id, long time, int x, int y, int clicks)
    {
        var contact = Find(id);
        if (contact is null)
        {
            return;
        }

        contact.X = x;
        contact.Y = y;
        if (_pair is { } pair && (pair.First == contact || pair.Second == contact))
        {
            EndPair(time, GesturePhase.Ended);
        }
        else if (contact.Dragging)
        {
            _output.Add(new GestureEvent(GestureKind.Drag, GesturePhase.Ended, time, id, x, y, x - contact.StartX, y - contact.StartY));
        }
        else if (!contact.Suppressed && !contact.LongPressFired && clicks >= 2)
        {
            _output.Add(new GestureEvent(GestureKind.DoubleTap, GesturePhase.Instant, time, id, x, y));
        }

        _contacts.Remove(contact);
    }

    public void Cancel(int id, long time)
    {
        var contact = Find(id);
        if (contact is null)
        {
            return;
        }

        if (_pair is { } pair && (pair.First == contact || pair.Second == contact))
        {
            EndPair(time, GesturePhase.Cancelled);
        }
        else if (contact.Dragging)
        {
            _output.Add(new GestureEvent(GestureKind.Drag, GesturePhase.Cancelled, time, id, contact.X, contact.Y, contact.X - contact.StartX, contact.Y - contact.StartY));
        }

        _contacts.Remove(contact);
    }

    public void CancelAll(long time)
    {
        while (_contacts.Count > 0)
        {
            Cancel(_contacts[0].Id, time);
        }
    }

    /// <summary>Fires the long press of a contact that has stayed put long enough as of <paramref name="now"/>.</summary>
    public void Advance(long now)
    {
        if (_contacts.Count != 1)
        {
            return;
        }

        var contact = _contacts[0];
        var due = contact.DownTicks + _settings.LongPressDuration.Ticks;
        if (!contact.Suppressed && !contact.Dragging && !contact.LongPressFired && due <= now)
        {
            contact.LongPressFired = true;
            _output.Add(new GestureEvent(GestureKind.LongPress, GesturePhase.Instant, due, contact.Id, contact.X, contact.Y));
        }
    }

    private Contact? Find(int id)
    {
        foreach (var contact in _contacts)
        {
            if (contact.Id == id)
            {
                return contact;
            }
        }

        return null;
    }

    private void StartPair(long time)
    {
        var first = _contacts[0];
        var second = _contacts[1];
        foreach (var contact in _contacts)
        {
            if (contact.Dragging)
            {
                _output.Add(new GestureEvent(GestureKind.Drag, GesturePhase.Cancelled, time, contact.Id, contact.X, contact.Y, contact.X - contact.StartX, contact.Y - contact.StartY));
                contact.Dragging = false;
            }

            contact.Suppressed = true;
        }

        var dx = (double)second.X - first.X;
        var dy = (double)second.Y - first.Y;
        _pair = new Pair(first, second, Math.Sqrt(dx * dx + dy * dy), Math.Atan2(dy, dx), (first.X + second.X) / 2.0, (first.Y + second.Y) / 2.0);
    }

    private void UpdatePair(Pair pair, long time)
    {
        var dx = (double)pair.Second.X - pair.First.X;
        var dy = (double)pair.Second.Y - pair.First.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        var angle = Math.Atan2(dy, dx);
        var turn = angle - pair.LastAngle;
        while (turn > Math.PI)
        {
            turn -= 2 * Math.PI;
        }

        while (turn < -Math.PI)
        {
            turn += 2 * Math.PI;
        }

        pair.LastAngle = angle;
        pair.Rotation += turn;
        var midX = (pair.First.X + pair.Second.X) / 2.0;
        var midY = (pair.First.Y + pair.Second.Y) / 2.0;
        var scale = pair.StartDistance > 0.0 ? distance / pair.StartDistance : 1.0;
        var id = pair.First.Id;

        if (!pair.Pinching && Math.Abs(distance - pair.StartDistance) >= GestureSettings.ToPixels(_settings.PinchThresholdMm, Dpi))
        {
            pair.Pinching = true;
            _output.Add(new GestureEvent(GestureKind.Pinch, GesturePhase.Began, time, id, (float)midX, (float)midY, scale: (float)scale));
        }
        else if (pair.Pinching)
        {
            _output.Add(new GestureEvent(GestureKind.Pinch, GesturePhase.Changed, time, id, (float)midX, (float)midY, scale: (float)scale));
        }

        if (!pair.Rotating && Math.Abs(pair.Rotation) >= _settings.RotateThresholdDegrees * Math.PI / 180.0)
        {
            pair.Rotating = true;
            _output.Add(new GestureEvent(GestureKind.Rotate, GesturePhase.Began, time, id, (float)midX, (float)midY, rotation: (float)pair.Rotation));
        }
        else if (pair.Rotating)
        {
            _output.Add(new GestureEvent(GestureKind.Rotate, GesturePhase.Changed, time, id, (float)midX, (float)midY, rotation: (float)pair.Rotation));
        }

        var tx = midX - pair.StartX;
        var ty = midY - pair.StartY;
        if (!pair.Panning && Math.Sqrt(tx * tx + ty * ty) >= GestureSettings.ToPixels(_settings.TwoFingerPanThresholdMm, Dpi))
        {
            pair.Panning = true;
            _output.Add(new GestureEvent(GestureKind.TwoFingerPan, GesturePhase.Began, time, id, (float)midX, (float)midY, (float)tx, (float)ty));
        }
        else if (pair.Panning)
        {
            _output.Add(new GestureEvent(GestureKind.TwoFingerPan, GesturePhase.Changed, time, id, (float)midX, (float)midY, (float)tx, (float)ty));
        }
    }

    private void EndPair(long time, GesturePhase phase)
    {
        if (_pair is not { } pair)
        {
            return;
        }

        var midX = (pair.First.X + pair.Second.X) / 2.0;
        var midY = (pair.First.Y + pair.Second.Y) / 2.0;
        var dx = (double)pair.Second.X - pair.First.X;
        var dy = (double)pair.Second.Y - pair.First.Y;
        var scale = pair.StartDistance > 0.0 ? Math.Sqrt(dx * dx + dy * dy) / pair.StartDistance : 1.0;
        var id = pair.First.Id;
        if (pair.Pinching)
        {
            _output.Add(new GestureEvent(GestureKind.Pinch, phase, time, id, (float)midX, (float)midY, scale: (float)scale));
        }

        if (pair.Rotating)
        {
            _output.Add(new GestureEvent(GestureKind.Rotate, phase, time, id, (float)midX, (float)midY, rotation: (float)pair.Rotation));
        }

        if (pair.Panning)
        {
            _output.Add(new GestureEvent(GestureKind.TwoFingerPan, phase, time, id, (float)midX, (float)midY, (float)(midX - pair.StartX), (float)(midY - pair.StartY)));
        }

        _pair = null;
    }

    private sealed class Contact
    {
        public Contact(int id, long downTicks, int x, int y)
        {
            Id = id;
            DownTicks = downTicks;
            StartX = x;
            StartY = y;
            X = x;
            Y = y;
        }

        public int Id { get; }

        public long DownTicks { get; }

        public int StartX { get; }

        public int StartY { get; }

        public int X { get; set; }

        public int Y { get; set; }

        public bool Dragging { get; set; }

        public bool LongPressFired { get; set; }

        public bool Suppressed { get; set; }
    }

    private sealed class Pair
    {
        public Pair(Contact first, Contact second, double startDistance, double startAngle, double startX, double startY)
        {
            First = first;
            Second = second;
            StartDistance = startDistance;
            LastAngle = startAngle;
            StartX = startX;
            StartY = startY;
        }

        public Contact First { get; }

        public Contact Second { get; }

        public double StartDistance { get; }

        public double LastAngle { get; set; }

        public double Rotation { get; set; }

        public double StartX { get; }

        public double StartY { get; }

        public bool Pinching { get; set; }

        public bool Rotating { get; set; }

        public bool Panning { get; set; }
    }
}
