using DotNetGE.Input;

namespace DotNetGE.Input.Cases;

/// <summary>The Gameplay Action Map the Cases declare: buttons, a one-dimensional axis and two two-dimensional axes. The generator gives each a typed handle.</summary>
[ActionMap("Gameplay")]
[ButtonAction("Jump")]
[ButtonAction("Fire")]
[Axis2DAction("Move")]
[Axis2DAction("Look")]
[Axis1DAction("Throttle")]
public static partial class Gameplay
{
}

/// <summary>The Menu Action Map: two buttons, pushed over Gameplay when a menu opens.</summary>
[ActionMap("Menu")]
[ButtonAction("Confirm")]
[ButtonAction("Cancel")]
public static partial class Menu
{
}

/// <summary>The default Bindings of the test Game, in the <c>.bindings</c> text syntax a Game ships.</summary>
public static class TestBindings
{
    /// <summary>Keyboard, mouse and gamepad Bindings for every Action of <see cref="Gameplay"/> and <see cref="Menu"/>.</summary>
    public const string Defaults = """
        {
          "actions": {
            "Gameplay.Jump": [
              { "id": "kb", "control": "key:Space" },
              { "id": "pad", "control": "pad:South" }
            ],
            "Gameplay.Fire": [
              { "id": "mouse", "control": "mouse:Left" },
              { "id": "trigger", "control": "padaxis:RightTrigger" }
            ],
            "Gameplay.Move": [
              { "id": "wasd", "up": "key:W", "down": "key:S", "left": "key:A", "right": "key:D", "processors": ["normalise"] },
              { "id": "stick", "x": "padaxis:LeftX", "y": "padaxis:LeftY", "processors": ["deadzone(0.2)"] }
            ],
            "Gameplay.Look": [
              { "id": "mouse", "x": "pointer:DeltaX", "y": "pointer:DeltaY", "processors": ["scale(0.5)"] }
            ],
            "Gameplay.Throttle": [
              { "id": "keys", "negative": "key:Down", "positive": "key:Up" }
            ],
            "Menu.Confirm": [
              { "id": "kb", "control": "key:Enter" },
              { "id": "pad", "control": "pad:South" }
            ],
            "Menu.Cancel": [
              { "id": "kb", "control": "key:Escape" },
              { "id": "pad", "control": "pad:East" }
            ]
          }
        }
        """;
}
