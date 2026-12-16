# Oracles

The Oracle infrastructure of ADR 0020, stored as ADR 0029 says. Native Oracles run in CI and development only, are never shipped and are never required on an author's machine.

- `manifest.json`: every native Oracle and every corpus above about 1 MB, by name, tool, kind (`tool` or `corpus`), version, https source and SHA-256, per platform (`win-x64`, `linux-x64`, `linux-arm64`, or `any`). Nothing is vendored and nothing is built from source. This is also the hash-pinned store for large corpora (no Git LFS): a corpus is an Oracle of kind `corpus`.
- `.cache/` (git-ignored): where `oracles fetch` puts them. Each Oracle is a directory with a `.oracle.json` marker, written last, after the SHA-256 was verified.
- `recordings.json`: the Recorded Oracle Outputs. Each entry names an Oracle, its arguments (`{input}` is the input file name; the tool runs in the input's directory), the input and the committed output. Recordings and corpora under about 1 MB are committed under `tests/`; the CI size budget (`DNGE0022`) fails a larger file.

Commands (run from anywhere in the repo; `build.cmd` or `./build.sh` take the same arguments):

```
dotnet run --project eng/Build -- oracles fetch [name...]       # download and hash-verify into .cache
dotnet run --project eng/Build -- oracles record [name...]      # regenerate recordings from the live Oracles
dotnet run --project eng/Build -- oracles drift [name...]       # rerun live Oracles and fail if a recording drifted
dotnet run --project eng/Build -- oracles check-tolerances --base origin/main
```

How it fits together:

- A test that needs an Oracle calls `OracleCache.Require("name")` (or `RequireExecutable`). Missing: skipped loudly on a developer machine, a failure when `CI=true`. The `ci` lane runs `oracles fetch` before it builds (projects that embed fetched corpora, such as the hb-shape fonts, need them at build time), so the Merge Gate has every Oracle that exists for its platform.
- A Recorded Oracle Output is never edited by hand. `oracles record` writes the output and stamps the hashes of the input, the output and the Oracle version into `recordings.json`; the `check` lane (`DNGE0021`) fails when any of them no longer matches, so there is no silent update path. Review the diff of a re-record like any other change.
- The nightly workflow `.github/workflows/nightly.yml` runs the `nightly` lane, which ends with `oracles drift`: it reruns each live Oracle and fails when a recording has drifted. The lane also runs every Case suite on fresh seeds (it sets `DOTNETGE_SEED_SALT` and prints it first; replay a night by setting the same value, and never set `DOTNETGE_SEED`, which the lane rejects).
- Tolerance files (`tolerances.json` beside a test, read with `ToleranceFile.Load`) hold named tolerances, each with a reason. Tightening needs no review. Loosening needs a new `loosened` entry (`from`, `to`, `reason`), which `oracles check-tolerances --base <ref>` enforces against the base branch.
- Random inputs: a Case calls `CaseSeed.Use()`. The seed is logged in the NDJSON report, and a failing Case prints a one-line `dotnet run --project eng/Build -- cases --hosts coreclr --case "<name>" --seed <n>` that reruns it. Seeds are fixed per commit in CI (derived from `GITHUB_SHA`) and fresh per nightly run (`DOTNETGE_SEED_SALT`).

Chromium for GUI layout (ADR 0012, ADR 0020):

- `chrome-headless-shell` (Chrome for Testing, pinned in `manifest.json`) is the differential Oracle of the layout engine. Each Yoga gentest fixture (v3.2.2, MIT, `tests/recordings/gui-layout/YOGA-LICENSE`) becomes one page, `tests/recordings/gui-layout/<Fixture>.html`, that lays out every root twice (ltr and rtl) and dumps each element's styles and border box as JSON; the recorded output is `<Fixture>.out.html`. Only `recordings.json` entries named `gui-layout-*` use it.
- Regenerate the pages with `node eng/oracles/gui-layout/make-pages.mjs <yoga checkout>`, then `oracles record gui-layout-<fixture>` for the changed ones. `tests/DotNetGE.Gui.Cases` embeds the outputs and compares the engine's rectangles with them, so the Cases run on CoreCLR, NativeAOT and Mono WASM without a browser.

Tint and naga for the WGSL Shader Compiler (ADR 0009, ADR 0020):

- `tint` (Dawn's compiler, pinned in `manifest.json`) is the verdict Oracle of the WGSL front-end. Its `recordings.json` entries (`tint-wgsl-own`, `tint-wgsl-cts`) use the `verdicts` mode: the Oracle runs once per input file in the corpus directory and the output is one `name TAB accept|reject|error` line per file (exit 0 is accept, exit 1 is reject). The recorded verdicts gate `CorpusAgreementCases`, and the nightly `oracles drift` reruns Tint over the corpus.
- naga is published only as a Rust crate, so it cannot be a hash-pinned download and is not in the manifest. Its verdicts are recorded by hand with `node eng/oracles/wgsl/record-naga.mjs <naga>` (the file names the version to install) into `tests/corpus/wgsl/*.naga.verdicts.txt` together with a SHA-256 of each program. They are compared and reported by the Cases, not gated, and are not drift-checked: re-record by hand when the pinned version changes.
- The CTS programs are a hash-sampled extract of the WebGPU CTS (`extract-cts.mjs`, `merge-cts.mjs`, `sample-cts.mjs` in `eng/oracles/wgsl/`, run by hand). Provenance, license and the method are in `tests/corpus/wgsl/README.md`.

FreeType for the glyph rasteriser (ADR 0015, ADR 0020):

- The same `chrome-headless-shell` is the differential Oracle of the text edit model (ADR 0026). `node eng/oracles/text-edit/make-page.mjs` writes `tests/recordings/text-edit/text-edit.html`: Lato Regular at 20 px in a `contenteditable` element, hand-written and seeded random operation sequences (`Selection.modify`, `execCommand`), and after each operation the DOM Selection offsets and text as JSON. `oracles record text-edit` records `text-edit.out.html`, which `tests/DotNetGE.Text.Editing.Cases` embeds. The deviations of the engine are the rules in that project's `allowlist.json`.
- `freetype` (the shared library inside the pinned freetype-py wheel, listed in `manifest.json`) is the reference rasteriser. It is not driven by `oracles record`: `dotnet run --project tests/DotNetGE.Text.Rendering.Cases.Host -- record-freetype` loads the library with `NativeLibrary`, renders the corpus (four OFL fonts, three integer pixel sizes, a fixed set of characters; see `RasterCorpus` in `tests/DotNetGE.Text.Rendering.Cases`) and writes `tests/recordings/freetype/rasters.txt`, which records the FreeType version, the font hashes and every bitmap. `record-freetype --check` reruns it and fails when the file drifted. The recording is outside `recordings.json`, so `DNGE0021` does not cover it; the Cases check its integrity themselves (the `text-raster-freetype-recording-integrity` Case) and embed it, so CoreCLR, NativeAOT and Mono WASM run them without the library.
- The fonts are the hash-pinned OFL corpora `font-gentium-plus-regular`, `font-lato-regular`, `font-source-sans-3-regular` and `font-spectral-regular`, embedded at build time like those of the shaping Cases.

FFmpeg for the FLAC and Vorbis decoders (ADR 0025, ADR 0020):

- `ffmpeg` (a hash-pinned static build, listed in `manifest.json`) is the reference FLAC and Vorbis decoder, and its FLAC and libvorbis encoders made the Case inputs (`node eng/oracles/audio/make-inputs.mjs <ffmpeg>`; the sources are synthetic and are not kept). Its `recordings.json` entries (`audio-*`) use the `binary` mode: the output is the Oracle's raw stdout (here `-f s16le -`, interleaved 16-bit PCM) written byte for byte, so it can be compared bit for bit (FLAC) or within a named tolerance (Vorbis, `vorbis-pcm16-lsb` in `tests/DotNetGE.Audio.Cases/tolerances.json`). The inputs (`.flac`, `.ogg`) and outputs (`.pcm`) are committed under `tests/recordings/audio/`, and the Audio Cases embed them, so CoreCLR, NativeAOT and Mono WASM run them without ffmpeg.
- Only the Windows build was verified by hand; the `linux-x64` and `linux-arm64` entries are pinned from the same ffmpeg-static release and are checked by the first CI run that fetches them (a different libavcodec build could move Vorbis output by an LSB; FLAC cannot move).

Check ids: `DNGE0020` manifest, `DNGE0021` recordings, `DNGE0022` size budget, `DNGE0023` Git LFS, `DNGE0024` tolerances, `DNGE0026` the Merge Gate tolerance gate found no base to compare with, `DNGE0025` the committed game Recording corpus (`tests/recordings/game`, ADR 0020) as a whole against a 256 KiB budget.
