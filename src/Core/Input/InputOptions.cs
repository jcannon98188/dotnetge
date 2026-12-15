using System;

namespace DotNetGE.Input;

/// <summary>How a Game's Input Service routes input (ADR 0031). Set on <see cref="DotNetGE.Hosting.GameOptions.Input"/> before the Game is created.</summary>
[UnstableApi]
public sealed class InputOptions
{
    /// <summary>The default most Local Players a Game has.</summary>
    public const int DefaultMaxLocalPlayers = 1;

    /// <summary>The most Local Players any Game can have.</summary>
    public const int MostLocalPlayers = 8;

    private int _maxLocalPlayers = DefaultMaxLocalPlayers;
    private float _buttonThreshold = 0.5f;
    private string _overridesName = "input-bindings";

    /// <summary>
    /// How many Local Players the Game has at most, from 1 to <see cref="MostLocalPlayers"/> (default 1). Each is a slot that owns devices; who plays and
    /// any lobby are the Game's.
    /// </summary>
    public int MaxLocalPlayers
    {
        get => _maxLocalPlayers;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MostLocalPlayers);
            _maxLocalPlayers = value;
        }
    }

    /// <summary>
    /// False (the default): Local Player 0 owns the keyboard, the pointer and the touch screen from the start, and a gamepad that connects joins the first
    /// Local Player without one. True: nothing is assigned until a device presses a button, which gives it the first free slot (and is not seen by the Game
    /// as a press); the Game can still assign devices itself with <see cref="InputService.AssignDevice"/>.
    /// </summary>
    public bool JoinByPress { get; set; }

    /// <summary>The name of the blob in the user-data Storage Area that holds the Binding Overrides (default <c>input-bindings</c>). A plain key: no path separators.</summary>
    public string OverridesName
    {
        get => _overridesName;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            if (value.Contains('/') || value.Contains('\\') || value is "." or "..")
            {
                throw new ArgumentException("A Storage name is a plain key: no path separators, not '.' or '..'.", nameof(value));
            }

            _overridesName = value;
        }
    }

    /// <summary>How far an analogue control must be pushed, after its processors, for a button Action to read as held (default 0.5, above 0 and at most 1).</summary>
    public float ButtonThreshold
    {
        get => _buttonThreshold;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, 0f);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1f);
            _buttonThreshold = value;
        }
    }

    /// <summary>The control that cancels a rebind capture (default the Escape key).</summary>
    public InputControl RebindCancel { get; set; } = InputControl.Key(Keys.Escape);
}
