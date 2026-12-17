# Visual foundation: asset licences and golden images for art

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). Sources for comparing art images in CI, and for vegetation assets a commercially shipped game may use. This is not legal advice: read each asset's licence line before use, and record its Provenance.

The engine's own content is generated ([visual-foundation-generators.md](visual-foundation-generators.md)). The licences below matter in two places:

- for a game that chooses to import meshes or textures, which stays a supported option;
- for reference data the tools compare Generator output against, which never ships.

Tags: [V] read at the source this session, [S] a secondary source or search summary (named), [M] memory, [A] analysis.

## Licences

### Quixel Megascans (Fab)

- [V] Epic (March 2025): "You can use Fab Standard licensed assets in any engine or tool, assuming the file formats are compatible." Under the older Epic Content License, assets taken under the Unreal plan were restricted to Unreal Engine (https://forums.unrealengine.com/t/megascans-update-march-2025/2419561).
- [V] The Fab licence summary allows commercial distribution of Projects with the assets incorporated, and sharing with collaborators "via a private repository". It forbids redistributing an asset "for free on a standalone basis" (https://www.fab.com/eula). The binding full text was not read; that page is a summary.
- [S] Downloads from Bridge or Quixel.com keep the older terms unless claimed again on Fab (https://3dxdev.com/assets/quixel-megascans-free-fab/).
- [S] On 2026-11-05 Quixel made its whole library (about 23,000 assets) free on Fab, with no announced end. Megaplants is a procedural vegetation library for Unreal 5.7 and later, so it needs exported meshes outside Unreal (https://digitalproduction.com/2026/11/13/quixel-megascans-free-again/).
- **For us** [A]:
  - A private game may use Fab-claimed Megascans.
  - This public MIT repository, its sample and its tests may not contain them.
  - The engine's own default content must be CC0 or our own.

### CC0 libraries

- [V] **Poly Haven:** every HDRI, texture and model is CC0, including redistribution in sold products. Its site art is not CC0, and bulk scraping needs permission (https://polyhaven.com/license).
  - Its nature models number about a hundred. Among them: fir and pine trees and saplings, shrubs, a fern, Bermuda and medium grass, moss, nettle, dandelion, celandine, dead trunks, bark debris and roots (https://api.polyhaven.com/assets?type=models&c=nature).
  - There are few broadleaf trees. The models are scan-heavy, so they need Detail Levels and Impostors.
- [V] **ambientCG:** every asset is CC0, and raw files may ship in a game (https://docs.ambientcg.com/license/). Its categories include Bark, Leaf, Leaf Set, Scattered Leaves, Grass and Foliage (https://ambientcg.com/list?type=material&q=bark).
- [V] **Kenney:** CC0, but stylised, not photoreal (https://kenney.nl/support).

### Tools

- [V] **SpeedTree:**
  - Pricing: Indie is US$19 a month under US$100k revenue, and Pro US$899 a year under US$1M. Only Enterprise includes the runtime SDK.
  - Output: exports (OBJ, FBX, USD, with atlases and LODs) work in any engine, but trees "cannot be resold or redistributed" (https://unity.com/products/speedtree).
  - For us: usable for a private game, never for this repository.
- [V] **The Grove:** trees may be used only where they "can not be extracted", are "not the main subject", and the product is not a tool. Distributing its tree models is forbidden (https://www.thegrove3d.com/license/). That is a poor fit for a forest-focused engine sample.
- [S] **Blender:** its FAQ treats output as the user's own, outside the GPL (https://www.blender.org/support/faq/). The page refused our fetch, so quote it before relying on it.
  - Add-ons that call `bpy`, such as Sapling Tree Gen (GPL-3.0-or-later, https://extensions.blender.org/add-ons/sapling-tree-gen/), are GPL. Their code must not enter the repository, but their output is ours.
  - Blender's bundled Essentials assets are CC0 [S].
- [A] **Our own Generators** have no licence question at all. That is their lasting value even when surface detail comes from scans.

### What to use for which purpose

| Use | Source |
| --- | --- |
| Engine defaults, the public sample, tests | Generators and their Recipes |
| Reference to tune Generators against (tooling only, never shipped) | CC0 scans (Poly Haven, ambientCG), our own photographs, published botanical measurements |
| A game that imports content | Any of those, plus Fab Megascans, SpeedTree exports, and paid packs, each with Provenance |
| Never | Assets from other games; anything with a no-extraction or tool clause in a public repository |

## Golden images for art

What shipped and open engines do:

- [V] **NVIDIA FLIP:** BSD-3-Clause, with tinyexr BSD-3 and stb_image MIT. It ships a single C++ header and a Python package, and gives a per-pixel perceptual error map in [0, 1] (https://github.com/NVlabs/flip). The paper is in the ACM CGIT proceedings (2020, DOI 10.1145/3406183) [S]. We already use it as an advisory check ([editor-and-tools.md](../design/editor-and-tools.md)).
- [V] **Unity's Graphics Test Framework** fails an image on three thresholds (https://docs.unity3d.com/Packages/com.unity.testframework.graphics@7.8/api/UnityEngine.TestTools.Graphics.ImageComparisonSettings.html):
  - a mean error;
  - a per-pixel perceptual delta-E, below which a pixel is ignored;
  - a ratio of failing pixels.
- [V] **Unreal's screenshot tool** compares against an approved ground truth with tolerance presets (https://dev.epicgames.com/documentation/en-us/unreal-engine/screenshot-comparison-tool-in-unreal-engine).
  - Its default is Low, not Zero, because TAA moves every pixel.
  - A failure is reviewed in a browser, where the reference can be replaced.
- [V] **Filament** keeps per-platform goldens in a separate repository, and a commit-message flag accepts new ones (https://github.com/google/filament/tree/main/test/renderdiff).
- [V] **Bevy** hashes each screenshot first, then compares exactly or with FLIP for stochastic effects. Reviewers see only changed images, and the comparison is scheduled on main, not on every PR (https://pixel-eagle.com/blog/bevy-rendering-regressions-case-study/).
- [M] SSIM (Wang et al., IEEE TIP 2004) is cheaper but tracks perceived error less well than FLIP.

**Proposed rule** [A]:

- **Gameplay Output:** exact hashes, unchanged.
- **Renderer goldens on lavapipe:** today's rule (16/255 and 0.1% of pixels), over fixture content.
- **Contact Sheets and scene goldens (Visual Output):** first the image hash. If it differs, run FLIP, and fail when the mean FLIP is over 0.02 or the 99th percentile is over 0.3 without a Look Revision change. Both thresholds are to be tuned on the first ten real art changes.
  - A Look Revision change with `--update` accepts the new image in the same commit.
  - A failed comparison writes the FLIP map beside the images.
- **Hard failures** stay exact: missing geometry, a budget overrun, a silhouette outside 15%, NaNs.
