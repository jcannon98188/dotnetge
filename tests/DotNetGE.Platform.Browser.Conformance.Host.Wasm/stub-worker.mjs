// A stand-in Worker Host worker for Shim Cases that need no runtime: it answers the handshake and tells the page, through the window title, what the init message
// handed it (the Case reads document.title). It is what lets a Case see that a canvas really arrived as an OffscreenCanvas and an audio port as a MessagePort.
self.onmessage = (event) => {
  const message = event.data;
  if (message?.type !== 'init') return;
  const facts = [
    `graphics:${message.graphics ? message.graphics.canvas instanceof OffscreenCanvas : 'none'}`,
    `audio:${message.audio ? message.audio.port instanceof MessagePort : 'none'}`,
    `surface:${message.surface.width}x${message.surface.height}`,
  ];
  self.postMessage({ type: 'title', text: facts.join(';') });
  self.postMessage({ type: 'ready', protocol: message.protocol, interfaceVersion: message.interfaceVersion });
};
