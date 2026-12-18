namespace Stress3D;

/// <summary>The default Bindings of the stress demo in the <c>.bindings</c> text a Game ships (ADR 0031): Up, Right, Space or the pad's north button step the scale up a level, Down, Left or the south button step it down.</summary>
public static class StressBindings
{
    /// <summary>Keyboard and gamepad Bindings for every Action of <see cref="Controls"/>.</summary>
    public const string Defaults = """
        {
          "actions": {
            "Controls.ScaleUp": [
              { "id": "up", "control": "key:Up" },
              { "id": "right", "control": "key:Right" },
              { "id": "space", "control": "key:Space" },
              { "id": "pad", "control": "pad:North" }
            ],
            "Controls.ScaleDown": [
              { "id": "down", "control": "key:Down" },
              { "id": "left", "control": "key:Left" },
              { "id": "pad", "control": "pad:South" }
            ]
          }
        }
        """;
}
