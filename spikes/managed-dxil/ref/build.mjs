// Compiles the HLSL reference corpus with DXC (the oracle): container (.dxil) plus textual IR (.ll) for each entry point.
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const dir = path.dirname(fileURLToPath(import.meta.url));
const dxc = process.env.DXC ?? 'C:/Program Files (x86)/Windows Kits/10/bin/10.0.26100.0/x64/dxc.exe';
const jobs = [
  ['cs_fill', 'cs_fill.hlsl', 'main', 'cs_6_0'],
  ['cs_scale', 'cs_scale.hlsl', 'main', 'cs_6_0'],
  ['sprite_vs', 'sprite.hlsl', 'vs', 'vs_6_0'],
  ['sprite_ps', 'sprite.hlsl', 'ps', 'ps_6_0'],
  ['pbr_vs', 'pbr.hlsl', 'vs', 'vs_6_0'],
  ['pbr_ps', 'pbr.hlsl', 'ps', 'ps_6_0'],
  ['post_vs', 'post.hlsl', 'vs', 'vs_6_0'],
  ['post_ps', 'post.hlsl', 'ps', 'ps_6_0'],
];
for (const [name, src, entry, profile] of jobs) {
  const r = spawnSync(dxc, ['-T', profile, '-E', entry, '-Fo', path.join(dir, name + '.dxil'), '-Fc', path.join(dir, name + '.ll'), path.join(dir, src)], { encoding: 'utf8' });
  console.log(name, r.status === 0 ? 'ok' : 'FAILED\n' + r.stdout + r.stderr);
}
