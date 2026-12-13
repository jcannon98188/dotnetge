---
kind: ticket
title: Browser message protocol and the packed RHI command stream
status: open
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide the wire formats of the worker-hosted browser design (ADRs 0006 and 0008), on top of the Platform Layer interface.

Questions to settle:
- The message protocol between the main-thread shim and the worker host: the message set, transferables, boot and handshake, the same-thread fallback placement running the same protocol, and the DOM-only devices that stay on the main half (audio, gamepad, fullscreen, pointer lock, IME).
- Input posted at event time from `pointerrawupdate` where available, and what other browsers do (the worker spike found per-animation-frame batching costs a whole display frame, ADR 0006).
- The packed per-Frame RHI command stream and its JS executor: opcode and handle encoding, how resources are referenced, how large buffer and texture uploads cross, error and validation reporting, and what the RHI's recording model must keep serialisable.
- Per-Frame interop stays blittable: the command stream is read from linear memory through one pointer-and-length call.
- How the protocol is tested without a real browser where possible.
