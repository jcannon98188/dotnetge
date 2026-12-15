// A stand-in Worker Host for Shim Cases that need no runtime: it records what the Shim posts and answers the handshake the way the Case dictates.
// `globalThis.__stubHost` is the Case's handle: `received` (every message the Shim posted, in order), `reply` (what to post after the init message).
export function createWorkerHost({ post }) {
  const handle = globalThis.__stubHost ??= { received: [], reply: null };
  return {
    receive(message) {
      handle.received.push(message);
      if (message?.type === 'init') {
        const reply = typeof handle.reply === 'function' ? handle.reply(message) : handle.reply ?? { type: 'ready', protocol: message.protocol, interfaceVersion: message.interfaceVersion };
        post(reply);
      }
    },
    stop() {},
  };
}
