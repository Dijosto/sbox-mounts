# Layered environment materials

The mount now enables all **64 authored `BLEND_DIFFUSE` material slots**, including
30 `BLEND_TINT_SECOND` slots that previously fell back to the primary diffuse texture.
17 of the layered slots use pixel tiling. The same tiling path also applies to
non-layered `PIXEL_TILE` materials.

This closes a material-import gap relative to the Source mount's layered surface
support. Roads, rooftops, facades and damaged walls keep their original texture
dependencies, mesh UVs and vertex painting.

## Source-derived behavior

The shipped Direct3D 9 pixel-shader bytecode was disassembled locally to recover
the following operations; no original shader binaries or textures are included here.

- Blend weight: `saturate((mask - vertexAlpha) * 15)`.
- `BLEND_MASK_D_A`: mask comes from **secondary-layer alpha**, not primary diffuse alpha.
- `BLEND_MASK_SEPERATE`: mask comes from the separate texture's **green** channel.
- Alpha-mask tint layers encode intensity in green, vertex-tint weight in blue and
  gloss in red. Their decoded RGB is `G * lerp(1, vertexRGB, B)`.
- Separate-mask tint layers use ordinary secondary RGB, multiplied by
  `lerp(vertexRGB, 1, maskTexture.R)`.
- Blend the entire RGBA value, retaining authored gloss for the reflection path.
- Untinted layers multiply the blended RGB by vertex RGB. Tinted layers do not
  receive that multiplication a second time.
- Pixel tiling repeats within the selected atlas cell at 10x UV frequency with a
  2% inset. Default cells are 4×4; `PTS_B` uses 2×1 and `PTS_C` uses 1×4.
  Explicit sampling derivatives prevent wrapped cell boundaries from selecting
  incorrect mip levels.

## Verification

- Complete offline regression passes, including all 64 layer definitions and texture
  dependencies. Prior fallback assertions were updated to require decoded layers.
- `VerifyLayeredMaterials.csx` checks GPU output for separate-mask channel selection,
  both tint encodings, layer-alpha selection and all three atlas layouts.
- Five original material resources load and render: Diamond Heist roof, Bank plaza,
  street facade and both specialized Slaughterhouse tile layouts. Captures inspected.
- Mount/shader packaging and installed artifact checks pass. Previous package backed up;
  installed DLL SHA-256:
  `DC1B8816C30A4C5F7E99FF22124A1765A9C44B2F19949EFB9F12D67F3356F110`.
  Fresh installed-client GPU assertions and all five original material previews pass;
  the client capture was inspected.

## Remaining material work

This is not complete Diesel shader parity. Secondary normal-map blending, separate
normal UV sets, vegetation bending, first-person detail, global environment mapping,
water-specialized shading and controller-driven material effects remain separate work.
Existing approximate roughness, lighting and reflection conversions remain in use.
