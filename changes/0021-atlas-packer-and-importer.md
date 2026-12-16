---
kind: feature
packages: DotNetGE.Content.Build
---
The Content Build packs PNGs into atlases: an `.atlas` file names a preset (`pixel` or `smooth`) and the image folders to pack, and the importer bakes the packed pages with their padding and sprite rectangles into one asset plus a sprite sub-asset for each image, which `DotNetGE.Graphics` loads.
