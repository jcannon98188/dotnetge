// A small PNG reader for the driver: the screenshots of Chromium (8-bit grey, RGB or RGBA, not interlaced) and the golden beside this file, decoded to RGBA bytes, and the golden comparison
// the lane applies to a canvas frame. The comparison is two named tolerances (tolerances.json): how far one channel of a pixel may be from the golden's, and what fraction of the pixels may be
// further than that.
import { inflateSync } from 'node:zlib';

const signature = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

/** Decodes PNG `bytes` to `{ width, height, data }` with `data` the RGBA bytes, row by row from the top. */
export function decodePng(bytes) {
  const png = Buffer.from(bytes);
  if (!png.subarray(0, 8).equals(signature)) throw new Error('not a PNG');
  let offset = 8;
  let header = null;
  const parts = [];
  while (offset < png.length) {
    const length = png.readUInt32BE(offset);
    const type = png.toString('latin1', offset + 4, offset + 8);
    const body = png.subarray(offset + 8, offset + 8 + length);
    if (type === 'IHDR') header = { width: body.readUInt32BE(0), height: body.readUInt32BE(4), depth: body[8], color: body[9], interlace: body[12] };
    else if (type === 'IDAT') parts.push(body);
    else if (type === 'IEND') break;
    offset += 12 + length;
  }
  if (!header) throw new Error('the PNG has no header');
  if (header.depth !== 8 || header.interlace !== 0 || ![0, 2, 6].includes(header.color)) throw new Error(`unsupported PNG (depth ${header.depth}, color type ${header.color}, interlace ${header.interlace})`);
  const channels = header.color === 6 ? 4 : header.color === 2 ? 3 : 1;
  const stride = header.width * channels;
  const raw = inflateSync(Buffer.concat(parts));
  const pixels = Buffer.alloc(stride * header.height);
  for (let y = 0; y < header.height; y++) {
    const filter = raw[y * (stride + 1)];
    const line = raw.subarray((y * (stride + 1)) + 1, (y + 1) * (stride + 1));
    const row = pixels.subarray(y * stride, (y + 1) * stride);
    const above = y > 0 ? pixels.subarray((y - 1) * stride, y * stride) : null;
    for (let i = 0; i < stride; i++) {
      const left = i >= channels ? row[i - channels] : 0;
      const up = above ? above[i] : 0;
      const upLeft = above && i >= channels ? above[i - channels] : 0;
      let predicted = 0;
      if (filter === 1) predicted = left;
      else if (filter === 2) predicted = up;
      else if (filter === 3) predicted = (left + up) >> 1;
      else if (filter === 4) {
        const p = left + up - upLeft;
        const pa = Math.abs(p - left);
        const pb = Math.abs(p - up);
        const pc = Math.abs(p - upLeft);
        predicted = pa <= pb && pa <= pc ? left : pb <= pc ? up : upLeft;
      } else if (filter !== 0) throw new Error(`unknown PNG filter ${filter}`);
      row[i] = (line[i] + predicted) & 0xff;
    }
  }
  const data = Buffer.alloc(header.width * header.height * 4);
  for (let i = 0; i < header.width * header.height; i++) {
    if (channels === 4) { data[i * 4] = pixels[i * 4]; data[(i * 4) + 1] = pixels[(i * 4) + 1]; data[(i * 4) + 2] = pixels[(i * 4) + 2]; data[(i * 4) + 3] = pixels[(i * 4) + 3]; }
    else if (channels === 3) { data[i * 4] = pixels[i * 3]; data[(i * 4) + 1] = pixels[(i * 3) + 1]; data[(i * 4) + 2] = pixels[(i * 3) + 2]; data[(i * 4) + 3] = 255; }
    else { data[i * 4] = data[(i * 4) + 1] = data[(i * 4) + 2] = pixels[i]; data[(i * 4) + 3] = 255; }
  }
  return { width: header.width, height: header.height, data };
}

/**
 * Compares `actual` to `golden` (both `{ width, height, data }`): a pixel differs when any of its channels is further than `channel` from the golden's. Returns the fraction of pixels that
 * differ, the largest channel difference, and whether the comparison passes (the sizes are the same and the fraction is at most `fraction`).
 */
export function compareImages(actual, golden, channel, fraction) {
  if (actual.width !== golden.width || actual.height !== golden.height) {
    return { ok: false, differing: 1, maxDifference: 255, reason: `the frame is ${actual.width}x${actual.height} but the golden is ${golden.width}x${golden.height}` };
  }
  const total = actual.width * actual.height;
  let differing = 0;
  let maxDifference = 0;
  for (let i = 0; i < total; i++) {
    let worst = 0;
    for (let c = 0; c < 4; c++) worst = Math.max(worst, Math.abs(actual.data[(i * 4) + c] - golden.data[(i * 4) + c]));
    maxDifference = Math.max(maxDifference, worst);
    if (worst > channel) differing++;
  }
  const share = differing / total;
  return { ok: share <= fraction, differing: share, maxDifference, reason: `${differing} of ${total} pixels differ by more than ${channel} (${(share * 100).toFixed(3)}%, allowed ${(fraction * 100).toFixed(3)}%), the largest difference is ${maxDifference}` };
}
