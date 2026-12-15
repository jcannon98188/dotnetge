// The `dotnetge-host` module the runtime imports (BrowserHost in C#): where Platform Commands arrive and are applied. Shared by the Worker Host and by
// the conformance bootstrap, so the suite exercises the very code a page runs.
import { decodeCommands, toBytes } from './protocol.mjs';

/**
 * @param {object} o
 * @param {() => any} o.exports      The runtime's BrowserHost exports (CompleteWrite, CompleteRead, ...), looked up when needed.
 * @param {object} o.storage         A Storage (see storage.mjs).
 * @param {(message: object) => void} o.send   Posts a control message to the Shim (`title`, `quit`, `failed`, ...).
 * @param {(interfaceVersion: number, protocolVersion: number) => void} [o.onReady]  The runtime started its Game.
 * @param {(reasonCode: string, detail: string) => void} [o.onFail]  The runtime reports a Start-up Failure.
 */
export function createHostImports({ exports, storage, send, onReady = () => {}, onFail = () => {} }) {
  return {
    sendCommands(message) {
      const commands = decodeCommands(toBytes(message));
      if (commands === null) throw new Error('the runtime sent a malformed command message');
      for (const command of commands) {
        switch (command.type) {
          case 'title': send({ type: 'title', text: command.text }); break;
          case 'quit': send({ type: 'quit' }); break;
          case 'write':
            storage.write(command.area, command.name, command.data, (status) => exports().CompleteWrite(command.id, status));
            break;
          case 'read':
            storage.read(command.area, command.name, (status, bytes) => exports().CompleteRead(command.id, status, bytes ?? new Uint8Array(0)));
            break;
        }
      }
    },
    fail(reasonCode, detail) { onFail(reasonCode, detail); },
    ready(interfaceVersion, protocolVersion) { onReady(interfaceVersion, protocolVersion); },
  };
}
