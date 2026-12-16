// The browser message protocol of ADR 0021, JavaScript side. Its twin is BrowserProtocol and the three codecs in C#; both are held to the same
// golden vectors (tests/DotNetGE.Platform.Browser.Cases/wire-vectors.json). Every hot-path message is a bare ArrayBuffer whose first
// little-endian u32 is its channel id; control messages (init, ready, failed, log, title, quit) are plain structured-clone objects.

/** The protocol version this build speaks. The first message each way carries it and a mismatch is fatal. */
export const PROTOCOL_VERSION = 1;
/** The Platform Layer interface version this build speaks (PlatformInterface.Version in C#). */
export const INTERFACE_VERSION = 1;

export const Channel = Object.freeze({ input: 1, lifecycle: 2, command: 3, firstDevice: 0x100 });

/** InputEventKind in C#. Append-only. */
export const InputKind = Object.freeze({
  None: 0, KeyDown: 1, KeyUp: 2, Text: 3, PointerMove: 4, PointerDown: 5, PointerUp: 6, FocusGained: 7, FocusLost: 8, QuitRequested: 9,
  Resumed: 10, StorageWriteCompleted: 11, StorageReadCompleted: 12,
});

/** StorageStatus in C#. */
export const StorageStatus = Object.freeze({ Ok: 0, Failed: 1, NotFound: 2 });

/** StorageArea in C#. */
export const StorageArea = Object.freeze({ UserData: 0, Cache: 1 });

export const INPUT_EVENT_SIZE = 32;

const HEADER = 16;
const pad4 = (n) => (n + 3) & ~3;
const utf8 = new TextEncoder();
const utf8Strict = new TextDecoder('utf-8', { fatal: true });

/** The Reason Code names of ADR 0022 that the browser layer produces (the Boot Manifest check in boot-manifest.mjs produces the first five). */
export const ReasonCode = Object.freeze({
  noGpuApi: 'no-gpu-api', noSuitableAdapter: 'no-suitable-adapter', featureMissing: 'feature-missing', limitTooLow: 'limit-too-low',
  deviceLost: 'device-lost', versionMismatch: 'version-mismatch', bootFailed: 'boot-failed',
});

/**
 * Encodes an Input Batch message. Each event is `{ kind, ticks?, a?, b?, c?, d?, text? }`; ticks are 100 ns units (a Number or a BigInt), and an
 * event with `text` becomes a Text event whose characters are appended to the batch's text arena.
 * @returns {ArrayBuffer}
 */
export function encodeInput(events, data = new Uint8Array(0)) {
  let text = '';
  const records = events.map((e) => {
    if (e.text !== undefined) {
      const a = text.length;
      text += e.text;
      return { kind: InputKind.Text, ticks: e.ticks ?? 0, a, b: e.text.length, c: 0, d: 0 };
    }
    return { kind: e.kind, ticks: e.ticks ?? 0, a: e.a ?? 0, b: e.b ?? 0, c: e.c ?? 0, d: e.d ?? 0 };
  });
  const textBytes = pad4(text.length * 2);
  const dataBytes = pad4(data.length);
  const buffer = new ArrayBuffer(HEADER + records.length * INPUT_EVENT_SIZE + textBytes + dataBytes);
  const view = new DataView(buffer);
  view.setUint32(0, Channel.input, true);
  view.setUint32(4, records.length, true);
  view.setUint32(8, text.length, true);
  view.setUint32(12, data.length, true);
  let offset = HEADER;
  for (const r of records) {
    view.setInt32(offset, r.kind, true);
    view.setBigInt64(offset + 8, BigInt(r.ticks), true);
    view.setInt32(offset + 16, r.a, true);
    view.setInt32(offset + 20, r.b, true);
    view.setInt32(offset + 24, r.c, true);
    view.setInt32(offset + 28, r.d, true);
    offset += INPUT_EVENT_SIZE;
  }
  for (let i = 0; i < text.length; i++) view.setUint16(offset + i * 2, text.charCodeAt(i), true);
  new Uint8Array(buffer, offset + textBytes, data.length).set(data);
  return buffer;
}

/**
 * Decodes an Input Batch message strictly (any inconsistency is `null`, never an exception).
 * @returns {{events: {kind:number,ticks:bigint,a:number,b:number,c:number,d:number}[], text: string, data: Uint8Array} | null}
 */
export function decodeInput(buffer) {
  const view = new DataView(buffer);
  if (buffer.byteLength < HEADER || view.getUint32(0, true) !== Channel.input) return null;
  const count = view.getUint32(4, true);
  const textUnits = view.getUint32(8, true);
  const dataBytes = view.getUint32(12, true);
  if (HEADER + count * INPUT_EVENT_SIZE + pad4(textUnits * 2) + pad4(dataBytes) !== buffer.byteLength) return null;
  const events = [];
  let offset = HEADER;
  for (let i = 0; i < count; i++, offset += INPUT_EVENT_SIZE) {
    if (view.getUint32(offset + 4, true) !== 0) return null;
    const e = {
      kind: view.getInt32(offset, true), ticks: view.getBigInt64(offset + 8, true),
      a: view.getInt32(offset + 16, true), b: view.getInt32(offset + 20, true), c: view.getInt32(offset + 24, true), d: view.getInt32(offset + 28, true),
    };
    if (e.kind === InputKind.Text && (e.a < 0 || e.b < 0 || e.a + e.b > textUnits)) return null;
    if (e.kind === InputKind.StorageReadCompleted && (e.c < 0 || e.d < 0 || e.c + e.d > dataBytes)) return null;
    events.push(e);
  }
  let text = '';
  for (let i = 0; i < textUnits; i++) text += String.fromCharCode(view.getUint16(offset + i * 2, true));
  const dataStart = offset + pad4(textUnits * 2);
  const bytes = new Uint8Array(buffer, 0, buffer.byteLength);
  for (let i = offset + textUnits * 2; i < dataStart; i++) if (bytes[i] !== 0) return null;
  for (let i = dataStart + dataBytes; i < buffer.byteLength; i++) if (bytes[i] !== 0) return null;
  return { events, text, data: bytes.slice(dataStart, dataStart + dataBytes) };
}

/** A Surface message: size in physical pixels and the display scale. */
export function encodeSurface(width, height, scale) {
  const buffer = new ArrayBuffer(20);
  const view = new DataView(buffer);
  view.setUint32(0, Channel.lifecycle, true);
  view.setUint32(4, 1, true);
  view.setInt32(8, width, true);
  view.setInt32(12, height, true);
  view.setFloat32(16, scale, true);
  return buffer;
}

export function encodeSuspend() { return lifecycle(2); }
export function encodeResume() { return lifecycle(3); }

function lifecycle(kind) {
  const buffer = new ArrayBuffer(8);
  const view = new DataView(buffer);
  view.setUint32(0, Channel.lifecycle, true);
  view.setUint32(4, kind, true);
  return buffer;
}

/** Decodes a lifecycle message, or `null`. */
export function decodeLifecycle(buffer) {
  if (buffer.byteLength < 8) return null;
  const view = new DataView(buffer);
  if (view.getUint32(0, true) !== Channel.lifecycle) return null;
  const kind = view.getUint32(4, true);
  if (kind === 1 && buffer.byteLength === 20) {
    const width = view.getInt32(8, true), height = view.getInt32(12, true), scale = view.getFloat32(16, true);
    if (width < 0 || height < 0 || !(scale > 0) || !Number.isFinite(scale)) return null;
    return { type: 'surface', width, height, scale };
  }
  if (kind === 2 && buffer.byteLength === 8) return { type: 'suspend' };
  if (kind === 3 && buffer.byteLength === 8) return { type: 'resume' };
  return null;
}

/**
 * Decodes a command message from the runtime into `{type:'quit'}`, `{type:'title', text}`, `{type:'write', id, area, name, data}` and
 * `{type:'read', id, area, name}`; a record with an opcode this build does not know is skipped by its length. Returns `null` when the message is
 * not exactly a valid command message.
 */
export function decodeCommands(input) {
  const buffer = input instanceof ArrayBuffer ? input : input.buffer.slice(input.byteOffset, input.byteOffset + input.byteLength);
  const view = new DataView(buffer);
  const bytes = new Uint8Array(buffer);
  if (buffer.byteLength < 4 || view.getUint32(0, true) !== Channel.command) return null;
  const commands = [];
  let offset = 4;
  const string = (at, start, end) => {
    const length = view.getUint32(at, true);
    if (start + pad4(length) > end || start + length > end) return null;
    for (let i = start + length; i < start + pad4(length); i++) if (bytes[i] !== 0) return null;
    try { return { text: utf8Strict.decode(bytes.subarray(start, start + length)), end: start + pad4(length), length }; } catch { return null; }
  };
  const plain = (name) => name.length !== 0 && !name.includes('/') && !name.includes('\\') && name !== '.' && name !== '..';
  while (offset < buffer.byteLength) {
    if (buffer.byteLength - offset < 8) return null;
    const opcode = view.getUint32(offset, true);
    const length = view.getUint32(offset + 4, true);
    offset += 8;
    if (length % 4 !== 0 || length > buffer.byteLength - offset) return null;
    const body = offset;
    const end = offset + length;
    offset = end;
    switch (opcode) {
      case 1:
        if (length !== 0) return null;
        commands.push({ type: 'quit' });
        break;
      case 2: {
        if (length < 4) return null;
        const s = string(body, body + 4, end);
        if (!s || s.end !== end) return null;
        commands.push({ type: 'title', text: s.text });
        break;
      }
      case 3: {
        if (length < 16) return null;
        const area = view.getUint32(body + 4, true);
        const s = string(body + 8, body + 16, end);
        const dataLength = view.getUint32(body + 12, true);
        if (area > 1 || !s || dataLength > end - s.end || s.end + pad4(dataLength) !== end || !plain(s.text)) return null;
        commands.push({ type: 'write', id: view.getInt32(body, true), area, name: s.text, data: bytes.slice(s.end, s.end + dataLength) });
        break;
      }
      case 4: {
        if (length < 12) return null;
        const area = view.getUint32(body + 4, true);
        const s = string(body + 8, body + 12, end);
        if (area > 1 || !s || s.end !== end || !plain(s.text)) return null;
        commands.push({ type: 'read', id: view.getInt32(body, true), area, name: s.text });
        break;
      }
      default:
        break;
    }
  }
  return commands;
}

/** Encodes commands (the runtime's own job; here for tests that play the runtime). */
export function encodeCommands(commands) {
  const parts = [];
  const words = (...values) => { const b = new Uint8Array(values.length * 4); const v = new DataView(b.buffer); values.forEach((x, i) => v.setUint32(i * 4, x >>> 0, true)); return b; };
  const padded = (bytes) => { const out = new Uint8Array(pad4(bytes.length)); out.set(bytes); return out; };
  for (const c of commands) {
    let opcode, body;
    if (c.type === 'quit') { opcode = 1; body = new Uint8Array(0); }
    else if (c.type === 'title') { const t = utf8.encode(c.text); opcode = 2; body = concat([words(t.length), padded(t)]); }
    else if (c.type === 'write') { const t = utf8.encode(c.name); opcode = 3; body = concat([words(c.id, c.area, t.length, c.data.length), padded(t), padded(c.data)]); }
    else if (c.type === 'read') { const t = utf8.encode(c.name); opcode = 4; body = concat([words(c.id, c.area, t.length), padded(t)]); }
    else throw new Error(`unknown command ${c.type}`);
    parts.push(words(opcode, body.length), body);
  }
  return concat([words(Channel.command), ...parts]).buffer;
}

function concat(chunks) {
  const out = new Uint8Array(chunks.reduce((n, c) => n + c.length, 0));
  let at = 0;
  for (const c of chunks) { out.set(c, at); at += c.length; }
  return out;
}

/** Normalises whatever the runtime's marshalling hands over for a byte array (Uint8Array, ArrayBuffer, plain array) to a Uint8Array. */
export function toBytes(value) {
  if (value instanceof Uint8Array) return value;
  if (value instanceof ArrayBuffer) return new Uint8Array(value);
  if (ArrayBuffer.isView(value)) return new Uint8Array(value.buffer, value.byteOffset, value.byteLength);
  return Uint8Array.from(value ?? []);
}
