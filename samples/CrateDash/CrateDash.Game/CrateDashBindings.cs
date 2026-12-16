namespace CrateDash;

/// <summary>The default Bindings of Crate Dash in the <c>.bindings</c> text a Game ships (ADR 0031): run with A and D or the arrow keys or the left stick, jump with Space, W, Up or the south button, restart with Enter, R or Start.</summary>
public static class CrateDashBindings
{
    /// <summary>Keyboard and gamepad Bindings for every Action of <see cref="Play"/>.</summary>
    public const string Defaults = """
        {
          "actions": {
            "Play.Move": [
              { "id": "wasd", "negative": "key:A", "positive": "key:D" },
              { "id": "arrows", "negative": "key:Left", "positive": "key:Right" },
              { "id": "stick", "control": "padaxis:LeftX", "processors": ["deadzone(0.2)"] }
            ],
            "Play.Jump": [
              { "id": "space", "control": "key:Space" },
              { "id": "w", "control": "key:W" },
              { "id": "up", "control": "key:Up" },
              { "id": "pad", "control": "pad:South" }
            ],
            "Play.Restart": [
              { "id": "enter", "control": "key:Enter" },
              { "id": "r", "control": "key:R" },
              { "id": "pad", "control": "pad:Start" }
            ]
          }
        }
        """;
}
