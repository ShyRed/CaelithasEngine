# Renderer fixture content

Frozen meshes and maps the renderer goldens draw (`FixtureContent`), so a Generator's Look Revision bump moves no
renderer golden ([testing-and-ci.md](../../../docs/design/testing-and-ci.md#screenshot-goldens)). Never regenerate
them to follow a Generator. Replace one only when a renderer test needs different content, and recapture its goldens in
the same change. They are not shipped.

Provenance: own work, CC0-1.0. Made on 2026-12-18 from commit `6cb7a09` by the engine's own Generators, on Windows x64:
`TreeGenerator` (`tree`, Version 3), `GrassGenerator` (`grass`, Version 1) and `MaterialTextureGenerator`
(`material-textures`, Version 1001001), all at Look Revision 0. Meshes went through `DetailLevel.ToMeshFileContent` and
`MeshFile.Write`, with one plain white material per slot as a placeholder: the tests set their own. Maps went through
Cook's `Ktx2Writer` (every level a Zstandard frame), and their blocks read back the same as the Generator made them.

| File | Made from | Read as |
| --- | --- | --- |
| `tree-level-0.mesh`, `tree-level-3.mesh` | `TreeSpecies.Broadleaf(Seed.From(3))`, Levels 0 and 3: bark on slot 0, leaf cards with wind words on slot 1 | Switch heights 0.5 and 0.09259259; Levels 1 and 2 repeat Level 3 |
| `meadow-level-0..3.mesh` | `GrassSpecies.Meadow(Seed.From(3))` | Switch heights 0.12, 0.06, 0.025, 0 |
| `flowers-level-0..3.mesh` | `GrassSpecies.Flowers(Seed.From(4))`: blades on slot 0, petals on slot 1 | As the meadow |
| `twig-albedo.ktx2`, `twig-normal.ktx2` | `MaterialTemplate.Twig`, `Seed.From(3)`, 128 texels: BC7 sRGB, BC5 | The tree's leaf atlas |
| `rock-*.ktx2`, `bark-*.ktx2` | `MaterialTemplate.Rock` and `.Bark`, `Seed.From(5)`, 64 texels: albedo, normal, height and occlusion-roughness-metallic | `materials-spheres`: the blocks as generated on Windows x64, which match its lavapipe golden within the rule (run 50266357381) |
| `leaf-albedo.ktx2`, `leaf-normal.ktx2` | `MaterialTemplate.Leaf`, `Seed.From(5)`, 64 texels | As above |

The bark and grass draw flat colours (`FixtureContent.Bark`, `Blade`, `Petals`), not frozen maps.

| File | Bytes | SHA-256 |
| --- | ---: | --- |
| `tree-level-0.mesh` | 850928 | `61ba5b6a4fe0c172d74f805e81a762b91e4f51af15dd17e4e29ade049107ece3` |
| `tree-level-3.mesh` | 36400 | `bed009fcd046050d84c4fdeaed211b5c4697a9918acbc31badd08c6a8b9ecbdc` |
| `meadow-level-0.mesh` | 9312 | `d1ce1e9ecc0c4c3e92e65fd0119ed08101251df1727a1289d360f44eac6df6df` |
| `meadow-level-1.mesh` | 6672 | `bcdd12dafcb27596045973f2c0122e40e2ca1e3d050f8740c73c1526f88ffb95` |
| `meadow-level-2.mesh` | 2832 | `36e6a84bafe77501f0e3479cebddb0a30b1d62be573032df0e2fa7563b17be18` |
| `meadow-level-3.mesh` | 1760 | `f14d77d06ba1ebb721b0340c45eff58f9054500caaf7376668733a3d416ef4b4` |
| `flowers-level-0.mesh` | 9632 | `7ca500466381aa214121fa91f363aa1b1012ee23e9aa2f4367628863dc5a025a` |
| `flowers-level-1.mesh` | 7296 | `4772859e91ad03d8f84e821fffcbeca48829b4796cb3ef09d27dd947db8e999f` |
| `flowers-level-2.mesh` | 4944 | `d644e8c05573a6d97abccf1ade7503fd38293137c6be49d4b8ff0e022a2cc74f` |
| `flowers-level-3.mesh` | 2944 | `6a4e21b4690866c8988218fc1fbceba0d98bd0ffdadfdba1876d893b7265aa17` |
| `twig-albedo.ktx2` | 13801 | `87ad6c8a8f7d0637d4c2ef58fff4a22cae7625f68088c0039995605243d56128` |
| `twig-normal.ktx2` | 13843 | `898e6ff43148aedf85288da194c58ba3bce30584ab020edfe60e3893fb6c4f67` |
| `rock-albedo.ktx2` | 5462 | `4589df0c0b015a9ef925d586302239d0b0d1fd8a1c55850233f5093c410515bd` |
| `rock-normal.ktx2` | 5877 | `4afe55e7bc3afffed8990e763aa73e789bb1f7d2dbd34647b80726417ca93bf0` |
| `rock-height.ktx2` | 3389 | `1a7b6fd44ec0ca35155d523ce7199d3f3c81b3b4ffc05671a51d4f3ce05b7823` |
| `rock-orm.ktx2` | 4359 | `1b323016f0fe1dbb6cd09c72e41dd6daa03ea627de882118410575bf9159b9c7` |
| `bark-albedo.ktx2` | 4339 | `44065f0fed20e2d4a818237797c6990c83560be3029a1127a5bafeaf1f809222` |
| `bark-normal.ktx2` | 5898 | `7785bbe0aa419208ccb7a498dc7a0f133b3ba609d72a36ed3df034d6685d73e6` |
| `bark-height.ktx2` | 3285 | `ef2b764dcd8ee3073cf27563af9f12abfb3fecf9539981c5492a41378801ee32` |
| `bark-orm.ktx2` | 4772 | `152cd97892b4a26260a6ea1c61d673b35adbd5061a0da91c3ebdfce78a63effe` |
| `leaf-albedo.ktx2` | 3106 | `21d74d55c69c7b367ce6655b059a6d869479fea1075b8685819581f9210dcd1c` |
| `leaf-normal.ktx2` | 5298 | `cc0cbbf1e249d3ec42ff7e6a454f739b52edd599fbf918e7129af409e8086107` |

`tree-level-0.mesh` is most of the 1.0 MB: 9,768 triangles at the Cooked Mesh's full-precision 64-byte vertices.
Write the meshes again only when `MeshFile.Version` changes, from these files rather than a Generator.
