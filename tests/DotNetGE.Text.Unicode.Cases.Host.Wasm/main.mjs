// Runs a published Mono WASM Case host under Node (the same driver as DotNetGE.Testing.Cases.Host.Wasm).
// Usage: node main.mjs <publish-dir>/wwwroot [--expect-count N] [--capability TAG] [--case NAME] [--list]
// The Case runner writes NDJSON to stdout; this process exits with the runner's exit code.
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const [root, ...caseArgs] = process.argv.slice(2);
if (!root) {
  console.error('usage: node main.mjs <publish-dir>/wwwroot [case flags]');
  process.exit(2);
}

const { dotnet } = await import(pathToFileURL(join(resolve(root), '_framework', 'dotnet.js')).href);
const { runMain } = await dotnet.withApplicationArguments(...caseArgs).create();
process.exit(await runMain());
