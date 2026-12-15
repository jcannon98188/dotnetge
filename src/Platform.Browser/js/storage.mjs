// Storage Areas for the browser layer (ADR 0016): named blobs in two areas, written and read through callbacks because the real store (IndexedDB) is
// asynchronous. A write replaces the whole blob in one step, so a reader finds the old content or the new, never a mixture, and a failed write leaves
// the old content. `done(status)` and `done(status, bytes)` use StorageStatus (0 Ok, 1 Failed, 2 NotFound).
import { StorageStatus } from './protocol.mjs';

const key = (area, name) => `${area}/${name}`;

/**
 * Keeps both areas in memory and completes every request before it returns. The conformance harness uses it so a Storage command is answered inside
 * the call that carried it; `peek` and `failNextWrite` give a test the out-of-band view and the fault injection the suite needs.
 */
export function createMemoryStorage() {
  const blobs = new Map();
  let failNext = false;
  return {
    kind: 'memory',
    write(area, name, bytes, done) {
      if (failNext) { failNext = false; done(StorageStatus.Failed); return; }
      blobs.set(key(area, name), bytes.slice());
      done(StorageStatus.Ok);
    },
    read(area, name, done) {
      const found = blobs.get(key(area, name));
      if (found) done(StorageStatus.Ok, found.slice()); else done(StorageStatus.NotFound, new Uint8Array(0));
    },
    peek(area, name) { const found = blobs.get(key(area, name)); return found ? found.slice() : null; },
    failNextWrite() { failNext = true; },
    clear() { blobs.clear(); failNext = false; },
  };
}

/**
 * Stores blobs in one IndexedDB object store. A write is one readwrite transaction that puts the whole value, which IndexedDB makes atomic: it
 * completes when the transaction commits (`oncomplete`) and fails on `onerror` or `onabort`, in which case nothing was stored.
 */
export function createIndexedDbStorage(name = 'dotnetge-storage', indexedDB = globalThis.indexedDB) {
  const store = 'blobs';
  let opened = null;
  const open = () => opened ??= new Promise((resolve, reject) => {
    const request = indexedDB.open(name, 1);
    request.onupgradeneeded = () => request.result.createObjectStore(store);
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
    request.onblocked = () => reject(new Error('IndexedDB open blocked'));
  });
  let failNext = false;
  return {
    kind: 'indexeddb',
    write(area, blob, bytes, done) {
      if (failNext) { failNext = false; done(StorageStatus.Failed); return; }
      const copy = bytes.slice();
      open().then((db) => {
        const tx = db.transaction(store, 'readwrite');
        tx.objectStore(store).put(copy, key(area, blob));
        tx.oncomplete = () => done(StorageStatus.Ok);
        tx.onerror = tx.onabort = () => done(StorageStatus.Failed);
      }, () => done(StorageStatus.Failed));
    },
    read(area, blob, done) {
      open().then((db) => {
        const request = db.transaction(store, 'readonly').objectStore(store).get(key(area, blob));
        request.onsuccess = () => {
          if (request.result === undefined) done(StorageStatus.NotFound, new Uint8Array(0));
          else done(StorageStatus.Ok, new Uint8Array(request.result));
        };
        request.onerror = () => done(StorageStatus.Failed, new Uint8Array(0));
      }, () => done(StorageStatus.Failed, new Uint8Array(0)));
    },
    failNextWrite() { failNext = true; },
    /** Reads a blob for a test, as a promise of the bytes or null. */
    async peek(area, blob) {
      const db = await open();
      return new Promise((resolve, reject) => {
        const request = db.transaction(store, 'readonly').objectStore(store).get(key(area, blob));
        request.onsuccess = () => resolve(request.result === undefined ? null : new Uint8Array(request.result));
        request.onerror = () => reject(request.error);
      });
    },
    /** Closes the database and deletes it (for tests). */
    async destroy() {
      if (opened) { (await opened).close(); opened = null; }
      await new Promise((resolve) => { const r = indexedDB.deleteDatabase(name); r.onsuccess = r.onerror = r.onblocked = () => resolve(); });
    },
  };
}
