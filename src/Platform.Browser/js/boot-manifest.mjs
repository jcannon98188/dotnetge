// The Boot Manifest check of ADR 0022: before the browser asks for a GPUDevice, the Worker Host compares the Features and Limits the build needs
// (the JSON the Launcher generator emits as GeneratedRequirements.BootManifestJson) with what the adapter offers, and a shortfall becomes a Startup
// Failure with a Reason Code instead of a half-working Game. This module is pure: it takes the `navigator.gpu` object (or a fake) as an argument.
import { ReasonCode } from './protocol.mjs';

/** The Limits where a smaller number is better: the adapter satisfies the manifest when it offers at most the number the manifest names. */
const LOWER_IS_BETTER = new Set(['minUniformBufferOffsetAlignment', 'minStorageBufferOffsetAlignment']);

/** Parses a Boot Manifest, or returns `{ failure }` when it is not the JSON shape ADR 0022 describes. */
export function parseBootManifest(text) {
  let value;
  try {
    value = typeof text === 'string' ? JSON.parse(text) : text;
  } catch (e) {
    return { failure: { reasonCode: ReasonCode.bootFailed, detail: `The Boot Manifest is not valid JSON: ${e.message}` } };
  }
  const list = (name) => (Array.isArray(value?.[name]) && value[name].every((f) => typeof f === 'string') ? value[name] : null);
  const requiredFeatures = list('requiredFeatures');
  const optionalFeatures = list('optionalFeatures');
  const minimumLimits = value?.minimumLimits;
  if (requiredFeatures === null || optionalFeatures === null || minimumLimits === null || typeof minimumLimits !== 'object' || Array.isArray(minimumLimits)) {
    return { failure: { reasonCode: ReasonCode.bootFailed, detail: 'The Boot Manifest is missing requiredFeatures, optionalFeatures or minimumLimits.' } };
  }
  return { manifest: { requiredFeatures, optionalFeatures, minimumLimits } };
}

/**
 * Compares a manifest with an adapter. Returns `null` when the adapter satisfies it, otherwise the first shortfall as `{ reasonCode, detail }`:
 * `feature-missing` naming the Feature, or `limit-too-low` naming the Limit, the number needed and the number offered.
 */
export function checkBootManifest(manifest, adapter) {
  for (const feature of manifest.requiredFeatures) {
    if (!adapter.features?.has(feature)) {
      return { reasonCode: ReasonCode.featureMissing, detail: `The GPU adapter does not support the required Feature '${feature}'.` };
    }
  }
  for (const [name, needed] of Object.entries(manifest.minimumLimits)) {
    const offered = adapter.limits?.[name];
    if (typeof offered !== 'number') {
      return { reasonCode: ReasonCode.limitTooLow, detail: `The GPU adapter does not report the Limit '${name}' (needed ${needed}).` };
    }
    const ok = LOWER_IS_BETTER.has(name) ? offered <= needed : offered >= needed;
    if (!ok) {
      return { reasonCode: ReasonCode.limitTooLow, detail: `The GPU adapter's Limit '${name}' is ${offered}; this build needs ${LOWER_IS_BETTER.has(name) ? 'at most' : 'at least'} ${needed}.` };
    }
  }
  return null;
}

/** The descriptor to pass to `adapter.requestDevice`: every required Feature, each optional Feature the adapter has, and the manifest's limits. */
export function deviceDescriptor(manifest, adapter) {
  return {
    requiredFeatures: [...manifest.requiredFeatures, ...manifest.optionalFeatures.filter((f) => adapter.features?.has(f))],
    requiredLimits: { ...manifest.minimumLimits },
  };
}

/**
 * Finds an adapter that satisfies the manifest. Returns `{ adapter }` or `{ failure: { reasonCode, detail } }` with `no-gpu-api` (there is no
 * `navigator.gpu`), `no-suitable-adapter` (it offers no adapter), `feature-missing` or `limit-too-low`.
 * @param {{requestAdapter: Function} | undefined} gpu  `navigator.gpu`
 */
export async function requestAdapter(gpu, manifest, options = {}) {
  if (!gpu) return { failure: { reasonCode: ReasonCode.noGpuApi, detail: 'This browser does not offer the WebGPU API.' } };
  let adapter;
  try {
    adapter = await gpu.requestAdapter(options);
  } catch (e) {
    return { failure: { reasonCode: ReasonCode.noSuitableAdapter, detail: `Asking for a GPU adapter failed: ${e?.message ?? e}` } };
  }
  if (!adapter) return { failure: { reasonCode: ReasonCode.noSuitableAdapter, detail: 'The browser has no GPU adapter to offer.' } };
  const shortfall = checkBootManifest(manifest, adapter);
  return shortfall ? { failure: shortfall } : { adapter };
}

/**
 * Finds an adapter and requests a device from it, wiring `device.lost` to `onLost(reasonCode, detail)` as a `device-lost` Startup Failure.
 * Returns `{ device, adapter }` or `{ failure }`.
 */
export async function acquireDevice(gpu, manifest, { onLost = () => {}, adapterOptions = {} } = {}) {
  const found = await requestAdapter(gpu, manifest, adapterOptions);
  if (found.failure) return found;
  let device;
  try {
    device = await found.adapter.requestDevice(deviceDescriptor(manifest, found.adapter));
  } catch (e) {
    return { failure: { reasonCode: ReasonCode.bootFailed, detail: `The GPU adapter would not give a device: ${e?.message ?? e}` } };
  }
  device.lost?.then((info) => { if (info?.reason !== 'destroyed') onLost(ReasonCode.deviceLost, `The GPU device was lost (${info?.reason ?? 'unknown'}): ${info?.message ?? ''}`); });
  return { device, adapter: found.adapter };
}
