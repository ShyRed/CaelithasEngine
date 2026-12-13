# Texture importer test fixtures

Source images the texture importer's golden and PSNR tests cook (`TextureImporterTests`). They are not shipped.

Provenance: own work, CC0. Written on 2026-12-13 by a short Python script (zlib for the PNGs, flat RGBE scanlines for
the HDR) from formulas: sine bands, hashed noise and a hard-edged disc for colour, the gradient of a sine height field
for the normal map, a ripple ramp for roughness, and a Gaussian sun over a sky gradient for HDR. The JPEG is
`colour_64.png` scaled to 37 × 23 by ffmpeg 9.0.1 (`-q:v 2`, 4:4:4, bit-exact flags).

| File | What it tests | Size | SHA-256 |
| --- | --- | --- | --- |
| `colour_64.png` | sRGB colour with an alpha fade: BC7 sRGB | 64 × 64 RGBA | `7e2b3061c0f56357143f3f537f2b2b0cb1ee045ae121eb85334164b23346c6e1` |
| `odd_37x23.jpg` | JPEG, sides not a multiple of 4, odd mips | 37 × 23 | `a6dcbb688b79067cabdb4f7a7a2be2d3cf8c54e45b5c5f47c5310fb68d679b77` |
| `bark_rough_32.png` | Linear data (`rough` in the name): BC7 unorm | 32 × 32 grey | `b5de8c3e6361ca2b2b06a41941c4636cff163e96737025641e9e912803fea496` |
| `rock_nor_gl_64.png` | Normal map, OpenGL +Y (`nor`): BC5 | 64 × 64 RGB | `1b4279ee07629526848d31eef059da0a2a5757af238ad42ff05948b80a26c93f` |
| `sky_32.hdr` | Radiance HDR, up to about 40: BC6H | 32 × 32 | `49b74f3c6187878283c13fcfe3cedae9fe9b6cc2fe869736fe90dce2f210c774` |
| `cutout_8.png` | Transparent texels keep their colour, in level 0 and the mips | 8 × 8 RGBA | `3b4b9f8c55d8b119248108b7f98b907ec04729f177edad0b5164006b0a5e379b` |
| `wide_65536x1.png` | A side over KTX2's 32768 limit is refused | 65536 × 1 grey | `1873950993773b57f8f2d355867c13815f2d08e2aacf507ebdbc0a65d939b3fa` |
