# Outlines, drop shadows and soft glows from a Glyph Atlas

Research date: 2026-12-24. Code read at `main` (3c4b0d3).

Claims from outside sources are cited with a tag such as [MSDFGEN]; the list is at the end. Statements marked **(derived)** are arithmetic or reasoning of this note, not taken from a source, and have not been verified by rendering.

## Summary

- All three effects are thresholds on distance. A hard or rounded outline is a second threshold outside the contour; a glow is a ramp outside it; a drop shadow is a second, offset read of the same field [VALVE].
- The alpha channel of an MTSDF holds the true distance, which is what glows, rounded outlines and soft shadows need. The median of RGB holds a perpendicular distance, which gives mitered outlines and thickness changes [ATLASGEN].
- The reach of any effect is half the distance range, in field pixels. With today's `range = 4` and field size 32 that is 2 field px, **6.25 % of the em**. At 16 px text it leaves about 0.5 screen px of outline **(derived)**.
- No shader in the engine draws these effects yet. The only MTSDF shader is in the image tests and reads RGB only; the GUI Renderer draws bitmap glyphs only.

## 1. What the engine produces today

| Item | Today | Where |
|---|---|---|
| Channels | RGB: per-channel pseudo-distance. A: true signed distance. 8 bit, `0.5 + d / range`, inside positive | `MtsdfGenerator.Encode`, `MtsdfBitmap` |
| Range | 4 field px in total (2 inside, 2 outside) | `MtsdfGenerator.DefaultRange` |
| Field size | 32 px per em | `TextQuads.DefaultFieldSize` |
| Glyph box | outline bounds expanded by `range / 2 + 1`, rounded out to whole px | `MtsdfGenerator.Generate` |
| Error correction | per texel only: where the median disagrees with alpha, RGB is replaced by alpha | `MtsdfGenerator.CorrectClashes` |
| Atlas | 512 px `rgba8unorm` pages, shelf packed, single level (no mips), a zero gutter of `padding` texels, budget 16384 texels per Frame | `GlyphAtlas` |
| Gutter used | 4 in the image-test scene, 2 in one atlas test, default 1 | `TextScene`, `AtlasCases` |
| Product rendering | bitmap mode only | `GuiRenderer`, `GuiShader` |
| MTSDF rendering | `fs_mtsdf`: median of RGB, one uniform scale per quad, no alpha, manual bilinear clamped to the glyph's texels | `tests/DotNetGE.Images.Cases/shaders/text.wgsl` |

Comparison with the reference tools: msdf-atlas-gen defaults to a pixel range of 2 and a size of 32 px per em [ATLASGEN, ATLASGEN-MAIN]. Today's range of 4 is wider than that default, and narrower than Godot's MSDF import default of 8 at size 48 [GODOT-IMPORT].

`fs_mtsdf` computes `clamp((median - 0.5) * range * scale + 0.5)`. That is the msdfgen shader [MSDFGEN] without its `max(..., 1.0)` floor on the screen pixel range and without the derivative form for perspective.

## 2. Sampling: how each effect works

Notation: `F` field size (px per em), `R` range (field px), `S` text size (screen px per em), `s = S / F` (screen px per field texel). `s * R` is what msdfgen calls `screenPxRange` [MSDFGEN].

```
msd  = median(t.r, t.g, t.b)          // sharp: fill, mitered outline
sd   = t.a                            // true distance: round outline, glow, shadow
px   = s * R
fill = clamp(px * (msd - 0.5) + 0.5, 0, 1)
```

The channels must be read as linear data, not sRGB [MSDFGEN, ATLASGEN]. `rgba8unorm` does that.

### Outline

Change the colour of texels whose distance lies between two thresholds [VALVE]. For a width of `w` screen px outside the contour **(derived)**:

```
edge  = clamp(px * (d - 0.5) + w + 0.5, 0, 1)
color = lerp(outlineColor, fillColor, fill);  alpha = max(fill, edge)
```

The choice of `d` sets the corner shape:

- `d = msd` gives mitered corners [ATLASGEN]. Far from the contour the three channels come from different edges, so artefacts are more likely the wider the outline **(derived)**. Mitered corners also reach past the round distance, and msdf-atlas-gen grows the box for them up to a miter limit (default 1) [ATLASGEN, ATLASGEN-GEOM, ATLASGEN-MAIN]. Our box has no miter allowance, so a long spike can be cut off at the box **(derived)**.
- `d = alpha` gives rounded outlines [ATLASGEN].
- Godot uses `d = min(msd, alpha)` for its MSDF outline [GODOT-SHADER]. Outside the contour this is in practice the true distance, so the result is rounded **(derived)**.

### Soft glow

Ramp a halo colour from the edge value 0.5 down towards 0 with `smoothstep` [VALVE]. It needs true distance; a PSDF or MSDF without alpha is not listed as supporting soft effects [ATLASGEN].

```
glow = smoothstep(0.5 - reach / R, 0.5, t.a)   // reach in field px, <= R/2
```

### Drop shadow

A second lookup at an offset texture coordinate, thresholded softly [VALVE]. TextMeshPro calls this the underlay: a second rendering of the text underneath, with its own offset, dilate and softness [TMP-SHADER].

Two ways to place it, with different limits **(derived)**:

1. **Second lookup inside the glyph's quad.** The shadow is cut off where the offset reaches past the quad's padding, and an unclamped read can reach the neighbouring atlas cell.
2. **A second quad moved by the offset.** The offset is unlimited. Only the softness and dilation are limited by `R`. This is the better fit for our quad lists.

Draw order matters: draw all shadows of a run, then all outlines, then all fills, or a glyph's effect covers its neighbour's fill **(derived)**. Godot's Label does three passes in that order [GODOT-LABEL]. `fs_mtsdf` and `GuiRenderer` composite one quad at a time, so they need separate passes or separate quads.

## 3. Limits on the atlas

### Usable width against range and field size

The field saturates at `R / 2` field px from the contour. The anti-aliased outer edge must reach zero before that, so **(derived)**:

```
max outline, screen px = s * R / 2 - 0.5 = S * R / (2 * F) - 0.5
max reach as a share of the em = R / (2 * F)
```

A soft outline or shadow spends the same budget: dilation plus half the softness width must stay within `R / 2`. Past the limit, the clamped value never reaches "fully outside", so the whole quad picks up a faint fill (the same failure as in [MSDF-107]). Clamp the width in the shader. Godot clamps to `R / 2 - 1` field px [GODOT-SHADER] and tells users to set the pixel range to at least twice the outline size [GODOT-FONTS]. TextMeshPro ties the usable outline width and underlay offset to the padding chosen at bake time (`Gradient Scale = padding + 1`) [TMP-SHADER], and its outline straddles the contour, half inside [TMP-SHADER].

Maximum outer outline in screen px at `F = 32` **(derived)**:

| `R` | reach (% em) | S=12 | S=16 | S=24 | S=32 | S=64 | S=128 |
|---|---|---|---|---|---|---|---|
| 4 (today) | 6.25 | 0.25 | 0.5 | 1.0 | 1.5 | 3.5 | 7.5 |
| 8 | 12.5 | 1.0 | 1.5 | 2.5 | 3.5 | 7.5 | 15.5 |
| 12 | 18.75 | 1.75 | 2.5 | 4.0 | 5.5 | 11.5 | 23.5 |

Field size does not buy width: at a fixed `R` in texels, a larger `F` makes the reach a smaller share of the em. Width comes from `R / F`. `F` sets how much shape detail the field can hold.

### Cost of a wider range

For a glyph whose outline is about 0.6 em by 0.7 em at `F = 32` (about 19 x 22 px) **(derived)**:

| `R` | box | texels | against today | glyphs per 16384-texel budget |
|---|---|---|---|---|
| 4 | 25 x 28 | 700 | - | about 23 |
| 8 | 29 x 32 | 928 | +33 % | about 17 |
| 12 | 33 x 36 | 1188 | +70 % | about 13 |

Generation time grows with the texel count, because `Sample` visits every edge for every texel. 8-bit precision stays adequate: one step is `R / 255` field px, or 0.03 field px at `R = 8`.

An asymmetric range spends more of the 8 bits and box outside than inside. msdf-atlas-gen offers it (`-apxrange`) [ATLASGEN], and Unreal's atlas data carries separate inner and outer spread in em [UE-ATLAS]. It helps outer effects and narrows the room for faux-bold thinning.

### Other constraints

- **One range per atlas.** `GlyphKey` and `AtlasEntry` do not record the range, so the renderer must pass the value its `OutlineGlyphSource` was built with.
- **Gutter.** The page gutter only protects filtering; it is zero and adds no effect reach. The reach lives inside the glyph box. A hardware sampler at a quad edge reads half into the gutter, so it should be at least 1 and assumes new textures are zero-filled **(derived)**.
- **Overlapping contours.** Our generator takes the distance to every edge, including edges buried inside an overlap. msdf-atlas-gen handles this with preprocessing or `-overlap` [ATLASGEN]. For a point outside the glyph the nearest edge is always on the union boundary, so outer effects are unaffected; inner outlines, inner glows and thinning can show seams **(derived)**.
- **Error correction.** msdfgen also looks for artefacts that arise from interpolation between texels, and protects edges and corners while doing so [MSDFGEN-EC]. Ours is per texel. This affects the median, not alpha.

## 4. Small sizes, distance and perspective

### The anti-aliasing floor

`screenPxRange` must never be below 1, and below 2 anti-aliasing will probably fail [MSDFGEN]. With `F = 32`, `R = 4`, `screenPxRange = S / 8`: 2 is reached at **16 px**, 1 at **8 px** **(derived)**. With `R = 8` the two points move to 8 px and 4 px.

The reason: when minified heavily, one screen pixel spans more distance than the field encodes, so even the darkest texel is read as part of the edge and grey rectangles appear. The fixes offered are a wider range, supersampling, or a float texture [MSDF-107]. Flooring the value at 1, as the reference shader does [MSDFGEN], keeps text from washing out but does not make it sharp.

Even above the floor, distance field text is less clear than rasterised text at small sizes, since there is no hinting [GODOT-FONTS, UE-SDF]. This is the reason for ADR 0015's two modes. Godot also notes that subpixel (LCD) anti-aliasing is not available for MSDF fonts [GODOT-FONTS].

Effects get worse first: below 16 px today there is under half a pixel of outline to work with (table above).

### Mipmaps

The sources disagree:

- msdfgen's author: do not use mipmaps for the SDF [MSDF-107]. Another report of bad small text was traced to the texture's default mipmap filter [MSDF-115].
- Godot offers mipmaps on MSDF fonts and says they improve quality "a little" below the default size [GODOT-FONTS, GODOT-IMPORT].

Mipmaps do not move the floor: `screenPxRange` depends on the screen size of the glyph, not on the level sampled **(derived)**. They can reduce shimmer, at the price of averaging channels separately, which does not preserve the median, and of wider gutters (about `2^L` texels for level `L`) **(derived)**. For this atlas, filled by sub-rectangle uploads into shelf-packed pages, mips are not worth it unless a render test shows shimmer that fading or switching representation cannot solve.

### Perspective

For 2D, `screenPxRange` can be a uniform. In 3D perspective compute it per fragment from derivatives [MSDFGEN]:

```
unitRange = pxRange / textureSize
screenTexSize = 1 / fwidth(uv)        // or per-component length of dpdx, dpdy
screenPxRange = max(0.5 * dot(unitRange, screenTexSize), 1.0)
```

This is what Godot ships [GODOT-SHADER]. It yields one width for both screen directions, so at grazing angles text blurs along one axis or aliases along the other **(derived)**. TextMeshPro has a "Perspective Filter" setting that softens text at sharp angles [TMP-SHADER]. Valve suggests widening the soft region under minification [VALVE].

Outline widths need a unit decision here. A width in em (or field px) scales with the text and is stable in world space; a width in screen px hits the `screenPxRange * 0.5` limit at a distance that depends on the camera. Clamp after converting to field units **(derived)**.

`fs_mtsdf` uses the quad's size ratio and `textureLoad`, so it is a 2D path only.

## 5. The same effects for exact-pixel coverage bitmaps

A coverage bitmap has no distance information, so each effect needs a new image or extra draws.

| Effect | Method | Source |
|---|---|---|
| Hard shadow | draw the same glyph again at a whole-pixel offset in the shadow colour, under the text | Godot Label shadow pass [GODOT-LABEL] |
| Outline | stroke the *outline* (not the bitmap) with radius `w` and a join style, rasterise, cache as a separate glyph, draw under the fill | FreeType `FT_Stroker` (round, bevel, miter joins) [FT-STROKE]; Godot does this with round joins [GODOT-TS] |
| Soft shadow, glow | blur the coverage (or the stroked coverage) with a Gaussian, cache as a separate glyph | CSS defines shadow blur as a Gaussian with standard deviation of half the blur radius [CSS] |

For this engine **(derived)**:

- `GlyphRasterizer` has no stroker. `GlyphKey` has no effect parameters, so outlined or blurred images need the style in the key.
- A blurred image must be padded by the blur extent, and the atlas budget and page space count it as another glyph.
- Dilating the coverage bitmap (a per-pixel maximum over a disc) is a cheaper stand-in for stroking at 1 to 2 px, with coarser edges.
- A possible shortcut without a stroker: run `MtsdfGenerator` at the exact physical size with `range = 2 * (w + 1)` and threshold the alpha channel. It gives a round outline or a soft falloff aligned to the same pixel grid as the coverage glyph. It costs brute-force generation per size and four bytes per texel unless only alpha is kept in an `r8unorm` page.

## 6. Options for DotNetGE (not decisions)

1. Write the MTSDF product shader with derivative-based `screenPxRange`, alpha for soft and round effects, median for fill, widths clamped to `R / 2 - 1` field px.
2. Raise the default range to 8 if outlines or glows are a wanted feature; it doubles the reach and halves the anti-aliasing floor for about a third more texels. Alternatively make range a per-atlas choice so effect-free text keeps 4.
3. Set the MTSDF atlas gutter from one place; the constructor doc says "the field range" while its default is 1.
4. Draw shadows as separate offset quads, and order shadow, outline, fill.
5. For bitmap mode, start with the hard offset shadow (no atlas change), then decide between a stroker and a per-size distance field for outlines.
6. Add image tests for an outline at the maximum width, small sizes near the 16 px floor, a font with overlapping contours, and a tilted plane.

## Sources

- [MSDFGEN] msdfgen README, shader and `screenPxRange`: https://github.com/Chlumsky/msdfgen/blob/master/README.md
- [MSDFGEN-EC] msdfgen error correction: https://github.com/Chlumsky/msdfgen/blob/master/core/MSDFErrorCorrection.h and https://github.com/Chlumsky/msdfgen/blob/master/core/generator-config.h
- [MSDF-107] msdfgen issue 107, maintainer's answer: https://github.com/Chlumsky/msdfgen/issues/107#issuecomment-633869690
- [MSDF-115] msdfgen issue 115: https://github.com/Chlumsky/msdfgen/issues/115
- [ATLASGEN] msdf-atlas-gen README: https://github.com/Chlumsky/msdf-atlas-gen/blob/master/README.md
- [ATLASGEN-MAIN] msdf-atlas-gen defaults: https://github.com/Chlumsky/msdf-atlas-gen/blob/master/msdf-atlas-gen/main.cpp
- [ATLASGEN-GEOM] msdf-atlas-gen box sizing: https://github.com/Chlumsky/msdf-atlas-gen/blob/master/msdf-atlas-gen/GlyphGeometry.cpp
- [VALVE] C. Green, Improved Alpha-Tested Magnification for Vector Textures and Special Effects, SIGGRAPH 2007: https://steamcdn-a.akamaihd.net/apps/valve/2007/SIGGRAPH2007_AlphaTestedMagnification.pdf
- [TMP-SHADER] TextMeshPro 3.2 Distance Field shader: https://docs.unity3d.com/Packages/com.unity.textmeshpro@3.2/manual/ShadersDistanceField.html
- [GODOT-FONTS] Godot, Using Fonts: https://docs.godotengine.org/en/stable/tutorials/ui/gui_using_fonts.html
- [GODOT-IMPORT] Godot, ResourceImporterDynamicFont: https://docs.godotengine.org/en/stable/classes/class_resourceimporterdynamicfont.html
- [GODOT-SHADER] Godot canvas shader, MSDF branch: https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_rd/shaders/canvas.glsl
- [GODOT-TS] Godot text server, stroked glyphs: https://github.com/godotengine/godot/blob/master/modules/text_server_adv/text_server_adv.cpp
- [GODOT-LABEL] Godot Label draw passes: https://github.com/godotengine/godot/blob/master/scene/gui/label.cpp
- [UE-SDF] Unreal Engine, Signed Distance Field Text Rendering: https://dev.epicgames.com/documentation/en-us/unreal-engine/using-signed-distance-field-text-rendering-in-unreal-engine
- [UE-ATLAS] Unreal `FSdfGlyphFontAtlasData` (seen as a search summary only, page not opened): https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/SlateCore/FSdfGlyphFontAtlasData
- [FT-STROKE] FreeType stroker header: https://github.com/freetype/freetype/blob/master/include/freetype/ftstroke.h
- [CSS] CSS Backgrounds and Borders 3, shadow blur: https://www.w3.org/TR/css-backgrounds-3/#shadow-blur
