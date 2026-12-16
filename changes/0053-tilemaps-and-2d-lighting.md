---
kind: spi
packages: DotNetGE.Graphics, DotNetGE.Renderer2D
---
Adds 2D tilemaps and 2D lighting to the 2D Renderer (ADR 0010), all in the Unstable tier. The Content Build imports Tiled maps (`.tmj` and `.tmx`, with their `.tsj` and `.tsx` tilesets) in the orthogonal, isometric and hexagonal projections into a baked tilemap asset; `TilemapLoader` loads it, uploading each tileset image as a nearest-filtered page, and the `Tilemap` Component draws it through the sprite batcher, so tiles sort and batch with sprites by their layers. Flipped tiles, layer opacity, offsets and tints, render order and the staggered hexagonal layouts are supported; objects in an object layer of class `occluder` become light occluders.

`Light2D` (point and spot), `ShadowCaster2D` and `AmbientLight2D` Components light a frame: `SpriteRenderer` takes a lit shader (`LitSpriteShader`) and a `SpriteLighting` and shades every sprite and tile with the ambient colour plus each light's falloff, with shadows cast by hulls that `LightHullBuilder` makes from polygons. Without a lit shader, or a frame without lights, drawing is unchanged.
