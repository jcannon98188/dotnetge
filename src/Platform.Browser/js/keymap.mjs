// Maps DOM keyboard events to the two key words of a KeyDown or KeyUp InputEvent (ADR 0016): `a` is the physical scancode (a USB HID usage id, the same
// numbering SDL uses, from `KeyboardEvent.code`), `b` the layout-dependent logical key: the lower-cased code point for a key that types a character, and
// 0x40000000 | scancode for any other key, so a Game sees the same values on every platform layer.

const codes = {
  Enter: 40, Escape: 41, Backspace: 42, Tab: 43, Space: 44, Minus: 45, Equal: 46, BracketLeft: 47, BracketRight: 48, Backslash: 49, Semicolon: 51,
  Quote: 52, Backquote: 53, Comma: 54, Period: 55, Slash: 56, CapsLock: 57, PrintScreen: 70, ScrollLock: 71, Pause: 72, Insert: 73, Home: 74,
  PageUp: 75, Delete: 76, End: 77, PageDown: 78, ArrowRight: 79, ArrowLeft: 80, ArrowDown: 81, ArrowUp: 82, NumLock: 83, NumpadDivide: 84,
  NumpadMultiply: 85, NumpadSubtract: 86, NumpadAdd: 87, NumpadEnter: 88, NumpadDecimal: 99, ContextMenu: 101,
  ControlLeft: 224, ShiftLeft: 225, AltLeft: 226, MetaLeft: 227, ControlRight: 228, ShiftRight: 229, AltRight: 230, MetaRight: 231,
};
for (let i = 0; i < 26; i++) codes[`Key${String.fromCharCode(65 + i)}`] = 4 + i;
for (let i = 1; i <= 9; i++) codes[`Digit${i}`] = 29 + i;
codes.Digit0 = 39;
for (let i = 1; i <= 12; i++) codes[`F${i}`] = 57 + i;
for (let i = 1; i <= 9; i++) codes[`Numpad${i}`] = 88 + i;
codes.Numpad0 = 98;

/** The scancode of a `KeyboardEvent.code` value, or 0 when this build has no number for it. */
export function scancodeOf(code) { return codes[code] ?? 0; }

/** The logical key word for a keyboard event's `key` and scancode. */
export function logicalKeyOf(key, scancode) {
  const points = key === undefined ? [] : [...key];
  if (points.length === 1) return points[0].toLowerCase().codePointAt(0);
  return 0x40000000 | scancode;
}

/** True when a keydown types text: a single printable character with no Control, Alt or Meta held (AltGr reports Control and Alt together and is let through). */
export function typesText(event) {
  const points = [...(event.key ?? '')];
  if (points.length !== 1) return false;
  if (event.ctrlKey && event.altKey) return true;
  return !event.ctrlKey && !event.metaKey && !event.altKey;
}
