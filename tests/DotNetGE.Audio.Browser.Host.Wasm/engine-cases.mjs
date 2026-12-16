// The Cases of the WebAudio Backend's JavaScript half, run under Node with no browser (main.mjs --engine): the wire format against the same hand-worked bytes the C#
// Cases read (tests/DotNetGE.Audio.Cases/webaudio-wire.json), the engine against a fake AudioContext (messages in, graph calls and completion records out), the
// gesture watch and both bridges. They print the same NDJSON as the C# Case runner and honour --expect-count, --case and --list. What a real WebAudio does with the
// graph is the job of the Chromium suite (Program.cs).
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  CommandFlags, CommandKind, CompletionKind, decodeCompletion, decodeMessage, encodeAddClip, encodeCommands, encodeCompletion, encodeRemoveClip, framesFromTicks,
} from '../../src/Audio.Browser/js/audio-protocol.mjs';
import { createAudioEngine, watchGestures } from '../../src/Audio.Browser/js/audio-engine.mjs';
import { attachEngine, createInbox, createSameThreadBridge, createWorkerBridge, moduleImports } from '../../src/Audio.Browser/js/audio-host.mjs';
import { attachPageAudio, createAudioImports } from '../../src/Audio.Browser/js/worker-extension.mjs';
import { FakeAudioContext, FakeEventTarget, createFakePorts } from './fake-audio.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const wire = JSON.parse(readFileSync(join(here, '..', 'DotNetGE.Audio.Cases', 'webaudio-wire.json'), 'utf8'));
const hex = (text) => Uint8Array.from(text.replaceAll(' ', '').match(/../g).map((byte) => parseInt(byte, 16)));
const MIX_BLOCK_SECONDS = 256 / 48000;

const cases = [];
const add = (name, fn) => cases.push({ name: `DotNetGE.Audio.Browser.EngineCases.${name}`, fn });

function equal(expected, actual, what) {
  const same = typeof expected === 'object' && expected !== null ? JSON.stringify(expected, replacer) === JSON.stringify(actual, replacer) : Object.is(expected, actual);
  if (!same) throw new Error(`${what}: expected ${JSON.stringify(expected, replacer)} but got ${JSON.stringify(actual, replacer)}`);
}
function replacer(_, value) {
  if (typeof value === 'bigint') return `${value}n`;
  if (ArrayBuffer.isView(value)) return [...value];
  return value;
}
function truthy(value, what) { if (!value) throw new Error(`${what}: expected a truthy value`); }
function near(expected, actual, tolerance, what) { if (!(Math.abs(expected - actual) <= tolerance)) throw new Error(`${what}: expected ${expected} within ${tolerance} but got ${actual}`); }
function throws(fn, what) {
  try { fn(); } catch { return; }
  throw new Error(`${what}: expected an exception`);
}

/** An engine on a fake context, with its completions decoded as they come. */
function setup({ state = 'suspended', channels = 2, maxVoices } = {}) {
  const context = new FakeAudioContext({ state });
  const completions = [];
  const errors = [];
  const engine = createAudioEngine({ context, channels, maxVoices, post: (record) => completions.push(decodeCompletion(record)), onError: (message) => errors.push(message) });
  return { context, engine, completions, errors };
}

const gainsOf = (...values) => values;
const start = (voice, clip, gains, { loop = false, pitch = 1, ticks = 0 } = {}) => ({ kind: CommandKind.startVoice, flags: loop ? CommandFlags.loop : 0, voice, clip, ticks, pitch, gains });
const send = (engine, commands, ticks = 0) => engine.receive(encodeCommands(commands, ticks));
const monoClip = (engine, id, samples, rate = 48000) => engine.receive(encodeAddClip(id, 1, rate, Int16Array.from(samples)));

// ---- the wire format, against the vectors shared with the C# Cases ----

add('An_add_clip_message_decodes_and_encodes_to_the_shared_bytes', () => {
  const v = wire.addClip;
  const bytes = hex(v.hex);
  const message = decodeMessage(bytes);
  equal('addClip', message.kind, 'kind');
  equal(v.clip, message.clip, 'clip');
  equal(v.channels, message.channels, 'channels');
  equal(v.rate, message.rate, 'rate');
  equal(v.samples.length, message.frames, 'frames');
  equal(v.samples, [...message.samples], 'samples');
  equal([...bytes], [...encodeAddClip(v.clip, v.channels, v.rate, Int16Array.from(v.samples))], 'encoded bytes');
});

add('A_remove_clip_message_decodes_and_encodes_to_the_shared_bytes', () => {
  const v = wire.removeClip;
  equal({ kind: 'removeClip', clip: v.clip }, decodeMessage(hex(v.hex)), 'message');
  equal([...hex(v.hex)], [...encodeRemoveClip(v.clip)], 'encoded bytes');
});

add('A_command_batch_decodes_and_encodes_to_the_shared_bytes', () => {
  const v = wire.commands;
  const message = decodeMessage(hex(v.hex));
  equal('commands', message.kind, 'kind');
  equal(BigInt(v.ticks), message.ticks, 'ticks');
  equal(v.commands.length, message.commands.length, 'count');
  v.commands.forEach((expected, i) => {
    const got = message.commands[i];
    equal(expected.kind, got.kind, `command ${i} kind`);
    equal(expected.flags, got.flags, `command ${i} flags`);
    equal(BigInt(expected.voice), got.voice, `command ${i} voice`);
    equal(expected.clip, got.clip, `command ${i} clip`);
    equal(BigInt(expected.ticks), got.ticks, `command ${i} ticks`);
    equal(expected.pitch, got.pitch, `command ${i} pitch`);
    expected.gains.forEach((g, c) => equal(g, got.gains[c], `command ${i} gain ${c}`));
    for (let c = expected.gains.length; c < 8; c++) equal(0, got.gains[c], `command ${i} unused gain ${c}`);
  });
  const encoded = encodeCommands(v.commands, v.ticks);
  equal([...hex(v.hex)], [...encoded], 'encoded bytes');
});

add('A_completion_record_decodes_and_encodes_to_the_shared_bytes', () => {
  for (const v of wire.completions) {
    const bytes = hex(v.hex);
    equal({ kind: v.kind, value: v.value, voice: BigInt(v.voice), frame: v.frame }, decodeCompletion(bytes), 'decoded');
    equal([...bytes], [...encodeCompletion({ kind: v.kind, value: v.value, voice: BigInt(v.voice), frame: v.frame })], 'encoded bytes');
  }
});

add('A_message_of_a_kind_it_does_not_know_or_that_ends_early_is_refused', () => {
  throws(() => decodeMessage(Uint8Array.of(9, 0, 0, 0)), 'unknown kind');
  throws(() => decodeMessage(hex(wire.addClip.hex).subarray(0, 25)), 'short add-clip');
  throws(() => decodeMessage(hex(wire.commands.hex).subarray(0, 40)), 'short command batch');
  throws(() => decodeMessage(Uint8Array.of(2, 0, 0)), 'short remove-clip');
});

add('Ticks_become_mix_frames_by_rounding_to_the_nearest_with_integer_arithmetic', () => {
  equal(0, framesFromTicks(0), 'zero');
  equal(48000, framesFromTicks(10000000n), 'a second');
  equal(0, framesFromTicks(104), '104 ticks are 0.4992 frames');
  equal(1, framesFromTicks(105), '105 ticks are 0.504 frames');
  equal(960, framesFromTicks(200000n), 'a fiftieth of a second');
  equal(48000 * 3600, framesFromTicks(36000000000n), 'an hour, beyond what a double keeps exactly in ticks times the rate');
});

// ---- the Audio Lock ----

add('A_context_that_is_not_running_is_reported_as_a_lock_when_the_engine_starts', () => {
  const { engine, completions } = setup({ state: 'suspended' });
  equal([{ kind: CompletionKind.lockChanged, value: 1, voice: 0n, frame: 0 }], completions, 'completions');
  equal(true, engine.locked, 'locked');
});

add('A_running_context_reports_no_lock_at_the_start_and_then_reports_each_change_of_its_state', () => {
  const { context, completions } = setup({ state: 'running' });
  equal([], completions, 'no completion at the start');
  context.currentTime = 2;
  context.setState('suspended');
  context.setState('suspended');
  context.setState('running');
  equal([{ kind: 1, value: 1, voice: 0n, frame: 96000 }, { kind: 1, value: 0, voice: 0n, frame: 96000 }], completions, 'completions');
});

add('A_gesture_that_lets_the_context_run_lifts_the_reported_lock', async () => {
  const { context, engine, completions } = setup({ state: 'suspended' });
  await engine.unlock();
  equal(1, context.resumes, 'resume calls');
  equal(['1', '0'], completions.map((c) => String(c.value)), 'lock values');
  equal(false, engine.locked, 'locked');
});

add('The_gesture_watch_asks_for_the_context_on_the_first_gesture_and_stops_listening_once_it_runs', async () => {
  const { context, engine } = setup({ state: 'suspended' });
  const target = new FakeEventTarget();
  watchGestures({ target, unlock: () => engine.unlock(), isUnlocked: () => context.state === 'running' });
  truthy(target.count() > 0, 'listening');
  context.resumeResult = 'reject';
  target.dispatch('pointerdown');
  await Promise.resolve();
  await Promise.resolve();
  equal(1, context.resumes, 'first gesture asks');
  truthy(target.count() > 0, 'a gesture the browser refused keeps the watch');
  context.resumeResult = 'resolve';
  target.dispatch('keydown');
  await Promise.resolve();
  await Promise.resolve();
  equal(2, context.resumes, 'second gesture asks');
  equal(0, target.count(), 'the watch ends when the context runs');
});

// ---- clips and Voices ----

add('A_clip_becomes_an_AudioBuffer_with_its_channels_split_and_each_sample_over_32768', () => {
  const { context, engine } = setup({ state: 'running' });
  engine.receive(encodeAddClip(4, 2, 24000, Int16Array.of(0, -32768, 16384, 32767, -16384, 8192)));
  send(engine, [start(1n, 4, gainsOf(1, 1))]);
  const buffer = context.sources[0].buffer;
  equal(2, buffer.numberOfChannels, 'channels');
  equal(3, buffer.length, 'frames');
  equal(24000, buffer.sampleRate, 'rate');
  equal([0, 0.5, -0.5], [...buffer.getChannelData(0)], 'left');
  equal([-1, 32767 / 32768, 0.25], [...buffer.getChannelData(1)], 'right');
});

add('A_mono_Voice_has_a_gain_node_per_output_channel_that_feeds_that_channel_and_starts_at_once', () => {
  const { context, engine } = setup({ state: 'running', channels: 2 });
  context.currentTime = 1.5;
  monoClip(engine, 0, [100, 200, 300]);
  send(engine, [start(1n, 0, gainsOf(0.5, 0.25), { loop: true, pitch: 1.5 })]);

  const [source] = context.sources;
  equal(true, source.loop, 'loop');
  equal(1.5, source.playbackRate.value, 'playback rate');
  equal(1.5, source.startedAt, 'start time');
  const voiceGains = context.gains.slice(1);
  equal([0.5, 0.25], voiceGains.map((g) => g.gain.value), 'gains');
  equal(2, voiceGains.length, 'one gain per channel');
  equal([0, 1], voiceGains.map((g) => g.connections.find((c) => c.to === context.mergers[0]).input), 'merger inputs');
  truthy(voiceGains.every((g) => source.connections.some((c) => c.to === g)), 'the source feeds every gain');
});

add('A_Voice_that_starts_later_than_its_Frame_begins_that_many_frames_after_the_current_time', () => {
  const { context, engine } = setup({ state: 'running' });
  context.currentTime = 2;
  monoClip(engine, 0, [1, 2, 3]);
  send(engine, [start(1n, 0, gainsOf(1, 1), { ticks: 200000n + 1000000n }), start(2n, 0, gainsOf(1, 1), { ticks: 1000000n }), start(3n, 0, gainsOf(1, 1), { ticks: 900000n })], 1000000n);
  near(2 + 960 / 48000, context.sources[0].startedAt, 1e-12, 'a fiftieth of a second later');
  equal(2, context.sources[1].startedAt, 'at the Frame');
  equal(2, context.sources[2].startedAt, 'a start before its Frame begins at once');
});

add('A_stereo_clip_is_split_into_left_and_right_gains_and_into_one_downmixed_gain_for_one_channel', () => {
  const stereo = setup({ state: 'running', channels: 2 });
  stereo.engine.receive(encodeAddClip(0, 2, 48000, Int16Array.of(1, 2, 3, 4)));
  send(stereo.engine, [start(1n, 0, gainsOf(0.7, 0.3))]);
  equal(1, stereo.context.splitters.length, 'splitters');
  equal(2, stereo.context.splitters[0].outputs, 'splitter outputs');
  const gains = stereo.context.gains.slice(1);
  equal([Math.fround(0.7), Math.fround(0.3)], gains.map((g) => g.gain.value), 'gains (the wire carries float32)');
  equal([0, 1], stereo.context.splitters[0].connections.map((c) => c.output), 'splitter outputs used');

  const mono = setup({ state: 'running', channels: 1 });
  mono.engine.receive(encodeAddClip(0, 2, 48000, Int16Array.of(1, 2, 3, 4)));
  send(mono.engine, [start(1n, 0, gainsOf(0.5))]);
  const downmix = mono.context.gains[1];
  equal(0.5, downmix.gain.value, 'gain');
  equal(1, downmix.channelCount, 'channel count');
  equal('explicit', downmix.channelCountMode, 'count mode');
  equal('speakers', downmix.channelInterpretation, 'interpretation');
  equal(0, mono.context.splitters.length, 'no splitter');
});

add('A_start_for_a_clip_the_engine_does_not_have_plays_nothing_and_says_nothing', () => {
  const { context, engine, completions, errors } = setup({ state: 'running' });
  send(engine, [start(1n, 99, gainsOf(1, 1))]);
  equal(0, context.sources.length, 'sources');
  equal([], completions, 'completions');
  equal([], errors, 'errors');
});

add('A_Voice_that_reaches_its_end_reports_VoiceFinished_with_the_frame_and_a_looping_one_does_not_end', () => {
  const { context, engine, completions } = setup({ state: 'running' });
  monoClip(engine, 0, [1, 2, 3]);
  send(engine, [start(7n, 0, gainsOf(1, 1)), start(8n, 0, gainsOf(1, 1), { loop: true })]);
  equal(2, engine.voiceCount, 'voices');
  context.currentTime = 0.5;
  context.sources[0].end();
  equal([{ kind: CompletionKind.voiceFinished, value: 0, voice: 7n, frame: 24000 }], completions, 'completions');
  equal(1, engine.voiceCount, 'voices after');
  truthy(context.gains.slice(1).some((g) => g.disconnected > 0), 'the ended Voice let go of its nodes');
});

add('A_stopped_Voice_stops_its_source_and_reports_nothing_even_when_the_browser_ends_it', () => {
  const { context, engine, completions } = setup({ state: 'running' });
  monoClip(engine, 0, [1, 2, 3]);
  send(engine, [start(7n, 0, gainsOf(1, 1))]);
  const [source] = context.sources;
  const onended = source.onended;
  send(engine, [{ kind: CommandKind.stopVoice, voice: 7n }]);
  equal(1, source.stopped, 'stop calls');
  equal(0, engine.voiceCount, 'voices');
  onended?.({ type: 'ended' });
  equal([], completions, 'completions');
  send(engine, [{ kind: CommandKind.stopVoice, voice: 7n }]);
  equal(1, source.stopped, 'a second stop is ignored');
});

add('An_update_ramps_each_gain_across_one_mix_block_from_where_it_is_and_changes_the_rate_at_once', () => {
  const { context, engine } = setup({ state: 'running' });
  monoClip(engine, 0, [1, 2, 3]);
  send(engine, [start(7n, 0, gainsOf(0.5, 0.25))]);
  context.currentTime = 1;
  send(engine, [{ kind: CommandKind.updateVoice, voice: 7n, pitch: 2, gains: gainsOf(1, 0) }]);

  const [left, right] = context.gains.slice(1);
  equal([['cancelScheduledValues', 1], ['setValueAtTime', 0.5, 1], ['linearRampToValueAtTime', 1, 1 + MIX_BLOCK_SECONDS]], left.gain.calls, 'left gain');
  equal(['cancelScheduledValues', 1], right.gain.calls[0], 'right cancels');
  equal(['linearRampToValueAtTime', 0, 1 + MIX_BLOCK_SECONDS], right.gain.calls[2], 'right ramps down');
  equal(['setValueAtTime', 2, 1], context.sources[0].playbackRate.calls[0], 'rate');
});

add('A_start_past_the_Voice_limit_and_a_start_of_an_empty_clip_finish_at_once_without_a_source', () => {
  const { context, engine, completions } = setup({ state: 'running', maxVoices: 2 });
  monoClip(engine, 0, [1, 2, 3]);
  engine.receive(encodeAddClip(1, 1, 48000, new Int16Array(0)));
  send(engine, [start(1n, 0, gainsOf(1, 1)), start(2n, 0, gainsOf(1, 1)), start(3n, 0, gainsOf(1, 1)), start(4n, 1, gainsOf(1, 1))]);
  equal(2, context.sources.length, 'sources');
  equal([3n, 4n], completions.map((c) => c.voice), 'finished Voices');
  equal(2, engine.voiceCount, 'voices');
});

add('Removing_a_clip_means_a_later_start_of_it_plays_nothing', () => {
  const { context, engine } = setup({ state: 'running' });
  monoClip(engine, 0, [1, 2, 3]);
  engine.receive(encodeRemoveClip(0));
  send(engine, [start(1n, 0, gainsOf(1, 1))]);
  equal(0, context.sources.length, 'sources');
  equal(0, engine.clipCount, 'clips');
});

// ---- pause-all ----

add('Pause_all_suspends_a_running_context_and_resume_all_runs_it_again_with_no_lock_reported', async () => {
  const { context, engine, completions } = setup({ state: 'running' });
  send(engine, [{ kind: CommandKind.pauseAll }]);
  equal(1, context.suspends, 'suspend calls');
  equal(false, engine.locked, 'a pause is not a lock');
  send(engine, [{ kind: CommandKind.resumeAll }]);
  await Promise.resolve();
  await Promise.resolve();
  equal(1, context.resumes, 'resume calls');
  equal('running', context.state, 'state');
  equal([], completions, 'completions');
  equal(false, engine.locked, 'locked');
});

add('A_resume_all_the_browser_refuses_ends_in_a_reported_lock', async () => {
  const { context, engine, completions } = setup({ state: 'running' });
  send(engine, [{ kind: CommandKind.pauseAll }]);
  context.resumeResult = 'reject';
  send(engine, [{ kind: CommandKind.resumeAll }]);
  await Promise.resolve();
  await Promise.resolve();
  equal([1], completions.map((c) => c.value), 'lock completions');
  equal(true, engine.locked, 'locked');
});

add('Pause_all_on_a_locked_context_leaves_it_alone_and_a_gesture_cannot_run_a_paused_one', async () => {
  const locked = setup({ state: 'suspended' });
  send(locked.engine, [{ kind: CommandKind.pauseAll }]);
  equal(0, locked.context.suspends, 'suspend calls');
  equal(false, locked.engine.locked, 'a paused engine is not locked');
  await locked.engine.unlock();
  equal(0, locked.context.resumes, 'unlock while paused');
  send(locked.engine, [{ kind: CommandKind.resumeAll }]);
  equal(true, locked.engine.locked, 'locked again after resume-all');
  equal([1, 0, 1], locked.completions.map((c) => c.value), 'lock, then no lock while paused, then lock again');
});

// ---- the engine's housekeeping ----

add('A_message_the_engine_cannot_handle_is_reported_and_the_next_one_still_works', () => {
  const { context, engine, errors } = setup({ state: 'running' });
  engine.receive(Uint8Array.of(42, 0, 0, 0));
  equal(1, errors.length, 'errors');
  monoClip(engine, 0, [1]);
  send(engine, [start(1n, 0, gainsOf(1, 1))]);
  equal(1, context.sources.length, 'sources');
});

add('Disposing_the_engine_stops_its_Voices_and_its_listener_and_ignores_what_comes_after', () => {
  const { context, engine } = setup({ state: 'running' });
  monoClip(engine, 0, [1, 2, 3]);
  send(engine, [start(1n, 0, gainsOf(1, 1), { loop: true })]);
  equal(1, context.listenerCount, 'listeners');
  engine.dispose();
  equal(1, context.sources[0].stopped, 'stop calls');
  equal(0, context.listenerCount, 'listeners after');
  send(engine, [start(2n, 0, gainsOf(1, 1))]);
  equal(1, context.sources.length, 'sources');
});

add('The_probe_reports_the_peak_and_the_root_mean_square_of_what_reaches_the_output', () => {
  const { context, engine } = setup({ state: 'running' });
  const analyser = context.gains[0].connections[0].to;
  analyser.samples = new Float32Array(2048).fill(0.5);
  analyser.samples[3] = -0.75;
  const probe = engine.probe();
  equal('running', probe.state, 'state');
  equal(0.75, probe.peak, 'peak');
  near(Math.sqrt(((2047 * 0.25) + 0.5625) / 2048), probe.rms, 1e-9, 'rms');
});

// ---- the bridges ----

add('The_inbox_hands_over_whole_records_only_and_in_order', () => {
  const inbox = createInbox();
  inbox.push(encodeCompletion({ kind: 0, voice: 1n }));
  inbox.push(encodeCompletion({ kind: 0, voice: 2n }));
  inbox.push(encodeCompletion({ kind: 0, voice: 3n }));
  equal(0, inbox.drain(new Uint8Array(23)), 'too small for one');
  const first = new Uint8Array(60);
  equal(48, inbox.drain(first), 'two fit in 60 bytes');
  equal([1n, 2n], [decodeCompletion(first.subarray(0, 24)).voice, decodeCompletion(first.subarray(24, 48)).voice], 'order');
  equal(24, inbox.drain(first), 'the third');
  equal(0, inbox.drain(first), 'then none');
});

add('The_same_thread_bridge_opens_a_fresh_engine_per_Backend_and_hands_completions_back_through_drain', () => {
  const context = new FakeAudioContext({ state: 'suspended' });
  const bridge = createSameThreadBridge({ context, onError: (m) => { throw new Error(m); } });
  bridge.open(2);
  const first = bridge.host.engine;
  const buffer = new Uint8Array(96);
  equal(24, bridge.drain(buffer), 'the lock record');
  equal({ kind: 1, value: 1, voice: 0n, frame: 0 }, decodeCompletion(buffer), 'record');
  bridge.send(encodeAddClip(0, 1, 48000, Int16Array.of(1, 2)));
  equal(1, first.clipCount, 'clips');
  bridge.open(2);
  truthy(bridge.host.engine !== first, 'a new engine');
  equal(0, bridge.host.engine.clipCount, 'a new engine has no clips');
  equal(24, bridge.drain(buffer), 'the new engine reports the lock too');
  equal(1, context.listenerCount, 'the old engine let go of its listener');
  const imports = moduleImports(bridge);
  equal(['close', 'drain', 'open', 'send'], Object.keys(imports).sort(), 'module imports');
  bridge.close();
  equal(null, bridge.host.engine, 'closed');
  equal(0, context.listenerCount, 'listeners after close');
});

add('The_split_placement_carries_each_call_to_the_engine_on_the_page_and_each_completion_back', () => {
  const context = new FakeAudioContext({ state: 'suspended' });
  const [workerPort, pagePort] = createFakePorts();
  const host = attachEngine({ context, port: pagePort, onError: (m) => { throw new Error(m); } });
  const bridge = createWorkerBridge({ port: workerPort });

  bridge.open(2);
  const buffer = new Uint8Array(96);
  equal(24, bridge.drain(buffer), 'the lock record arrived');
  const clip = encodeAddClip(0, 1, 48000, Int16Array.of(1, 2, 3));
  bridge.send(clip);
  equal(1, host.engine.clipCount, 'the clip reached the engine');
  equal(true, workerPort.sent.at(-1).transfer.length === 1, 'the message is transferred, not shared');
  equal([...clip], [...new Uint8Array(workerPort.sent.at(-1).data.message)], 'bytes');
  context.setState('running');
  equal(24, bridge.drain(buffer), 'the unlock record arrived');
  equal(0, decodeCompletion(buffer).value, 'unlocked');
  bridge.close();
  equal(null, host.engine, 'closed');
});

add('A_message_before_open_is_reported_to_the_page_and_does_not_throw', () => {
  const context = new FakeAudioContext({ state: 'running' });
  const errors = [];
  const [workerPort, pagePort] = createFakePorts();
  attachEngine({ context, port: pagePort, onError: (m) => errors.push(m) });
  const bridge = createWorkerBridge({ port: workerPort });
  bridge.send(encodeRemoveClip(0));
  equal(1, errors.length, 'errors');
});

add('The_gesture_watch_of_the_page_unlocks_the_current_engine_and_a_page_with_no_engine_unlocks_the_context', async () => {
  const context = new FakeAudioContext({ state: 'suspended' });
  const target = new FakeEventTarget();
  const bridge = createSameThreadBridge({ context, gestureTarget: target });
  target.dispatch('click');
  await Promise.resolve();
  await Promise.resolve();
  equal(1, context.resumes, 'a gesture before any Backend still unlocks the context');
  equal('running', context.state, 'state');
  equal(0, target.count(), 'the watch ended');
  bridge.open(2);
  equal(0, bridge.drain(new Uint8Array(24)), 'an engine on a running context has nothing to report');
});

add('The_page_audio_module_carries_a_Games_calls_over_a_real_message_channel_to_an_engine_on_the_page_and_its_completions_back', async () => {
  class SuspendedContext extends FakeAudioContext { constructor() { super({ state: 'suspended' }); } }
  const target = new FakeEventTarget();
  const errors = [];
  const page = attachPageAudio({ gestureTarget: target, onError: (m) => errors.push(m), AudioContextClass: SuspendedContext });
  try {
    const imports = createAudioImports({ port: page.port });
    equal(['close', 'drain', 'open', 'send'], Object.keys(imports).sort(), 'the functions the Backend imports');
    imports.open(2);
    const buffer = new Uint8Array(96);
    const arrived = async () => { for (let i = 0; i < 50; i++) { await new Promise((r) => setTimeout(r, 2)); const n = imports.drain(buffer); if (n > 0) return n; } return 0; };
    equal(24, await arrived(), 'the lock record crossed the channel');
    equal({ kind: 1, value: 1, voice: 0n, frame: 0 }, decodeCompletion(buffer), 'the Audio Lock');
    imports.send(encodeAddClip(0, 1, 48000, Int16Array.of(1, 2, 3)));
    for (let i = 0; i < 50 && page.host.engine.clipCount === 0; i++) await new Promise((r) => setTimeout(r, 2));
    equal(1, page.host.engine.clipCount, 'the clip reached the engine on the page');
    target.dispatch('click');
    equal(24, await arrived(), 'the gesture on the page lifted the lock and said so');
    equal(0, decodeCompletion(buffer).value, 'unlocked');
    equal([], errors, 'errors');
  } finally {
    page.dispose();
  }
});

/**
 * @param {{log: (line: string) => void, args: string[]}} options
 * @returns {Promise<number>} the exit code
 */
export async function runEngineCases({ log, args }) {
  if (args.includes('--list')) {
    for (const c of cases) log(JSON.stringify({ event: 'list', name: c.name, capabilities: [] }));
    return 0;
  }
  const only = args.indexOf('--case');
  const selected = only < 0 ? cases : cases.filter((c) => c.name === args[only + 1] || c.name.endsWith(`.${args[only + 1]}`));
  const expected = args.indexOf('--expect-count');
  log(JSON.stringify({ event: 'run-start', registered: cases.length, ...(expected >= 0 ? { expected: Number(args[expected + 1]) } : {}) }));
  let passed = 0;
  let failed = 0;
  for (const c of selected) {
    const started = performance.now();
    const duration = () => Math.round((performance.now() - started) * 1000) / 1000;
    try {
      await c.fn();
      passed++;
      log(JSON.stringify({ event: 'case', name: c.name, capabilities: [], outcome: 'passed', durationMs: duration() }));
    } catch (error) {
      failed++;
      log(JSON.stringify({ event: 'case', name: c.name, capabilities: [], outcome: 'failed', durationMs: duration(), message: String(error?.stack ?? error) }));
    }
  }
  const countOk = expected < 0 || Number(args[expected + 1]) === cases.length;
  if (!countOk) log(JSON.stringify({ event: 'error', message: `expected ${args[expected + 1]} Cases but ${cases.length} are registered` }));
  log(JSON.stringify({ event: 'run-end', total: selected.length, passed, failed, skipped: 0, ok: failed === 0 && countOk }));
  return failed === 0 && countOk ? 0 : 1;
}
