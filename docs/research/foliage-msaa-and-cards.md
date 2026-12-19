# Foliage cards and MSAA research (CaelithasEngine) - 2026-12

Date: 2026-12-16. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source or search summary (named); [M] = from memory, re-verify; [calc] = our arithmetic; [A] = analysis.

Scope: M3 slice 17's anti-aliasing of alpha-tested leaf cards, and MSAA in the forward renderer: resolve, Hi-Z, the exposure histogram and cost. Shading and wind are in [foliage-shading-and-wind.md](foliage-shading-and-wind.md). Today's cut-outs are dithered and sharpened by `fwidth` ([materials.md](../design/materials.md)); coverage-preserving mips are settled in [impostors.md](impostors.md) and [material-generators.md](material-generators.md) (Castaño 2010, http://the-witness.net/news/2010/09/computing-alpha-mipmaps/). Not repeated here.

## 1. Alpha-to-coverage in Vulkan

**Findings**
- [V] `alphaToCoverageEnable` builds a temporary mask from the alpha of fragment output location 0, index 0, and ANDs it with the coverage. The spec gives no conversion: the set bits should grow with alpha, and the pattern may vary with the framebuffer coordinate. An integer output skips it. https://docs.vulkan.org/spec/latest/chapters/fragops.html
- [V] A fragment shader's `SampleMask` output is ANDed too, and the pipeline's sample mask clears bits for samples it excludes. Same URL.
- [V] The pages say nothing about `rasterizationSamples = 1`. https://docs.vulkan.org/refpages/latest/refpages/source/VkPipelineMultisampleStateCreateInfo.html
- [S] On a one-sample target, drivers differ: NVIDIA dithers a half-coverage alpha, Mesa thresholds it, Direct3D draws nothing. A project had to `discard` below 0.5 when the target had one sample. https://github.com/Dylan-Weber/open-wallpaper-engine/pull/224 (search summary).
- [S] Golus: 4 samples give five opacity levels; some GPUs convert plainly and band on gradients, others force a dither. He sharpens alpha first: `(a - cutoff) / max(fwidth(a), 1e-4) + 0.5`. https://medium.com/@bgolus/anti-aliased-alpha-test-the-esoteric-alpha-to-coverage-8b177335ae4f (the page gave 403; from search summaries).
- [S] Under MSAA the fragment shader runs once per pixel, so a `discard` removes all samples of the pixel and gives no anti-aliasing (search summary, ae3d issue 1353).
- [V] Wyman and McGuire: alpha-to-coverage with `n` samples equals `n` alpha tests at thresholds `(i - 0.5) / n`; hardware dither patterns correlate between overlapping layers; coarse mips lower average alpha, so cards vanish with distance. https://cwyman.org/papers/i3d17_hashedAlpha.pdf (PDF text read locally).
- [V] Hashed alpha testing hashes object-space position at pixel scale for a stable noise that sticks to the surface; it cost 0.1 to 0.3 ms per frame at 1080p in their scenes and fades noise in by mip. Same PDF.
- [S] NVIDIA holds a patent on the stable hashing (US10417813B2). https://patents.google.com/patent/US10417813 (search summary). Our dither is interleaved gradient noise, not their hash.

**For us**
- [A] A2C only for leaf cut-out edges of masked materials, and only when the target has 2 or more samples. At 1 sample the existing dithered `discard` stays, as there is no vendor-neutral 1-sample A2C. That is two pipeline variants chosen by sample count.
- [A] Sharpen alpha with Golus's line, using coverage-preserving mips (Castaño), so the card's mass survives distance. Output the sharpened alpha in `.a` of `Scene Target` location 0 (it is `R16G16B16A16_SFLOAT`, so alpha exists); an RGB-only target would break A2C.
- [A] A2C covers the depth write per covered sample. The foliage pass therefore must not use a depth-equal test against an earlier pass that discarded; it draws after the pyramid with its own depth write ([rendering.md](../design/rendering.md)).
- [A] The Detail Level fade ([rendering.md](../design/rendering-scene.md#detail-levels-and-impostors)) says A2C replaces its dither under MSAA. The evidence says keep the noise `discard` for the fade: A2C gives only 3 or 5 levels and a vendor-defined pattern. Use A2C for the cut-out edge and the fade's discard on top, one noise source. This changes a design line; the slice should decide.
- [A] Do not take hashed alpha (patent, TAA-free noise stays visible) for M3.

## 2. MSAA targets and resolve

**Findings**
- [V] Required minimums: colour and depth framebuffer counts and sampled-image counts must include 1 and 4 samples (2 is not guaranteed). https://docs.vulkan.org/spec/latest/chapters/limits.html (Required Limits table).
- [S] Lavapipe reports 1 and 4 on Mesa 25.2 and earlier, 8 from Mesa 25.3; 2 is absent, and one report says a `Depth32Float` image had no multisampling. https://www.phoronix.com/news/LLVMpipe-8x-MSAA (search summary and project reports).
- [V] Depth and stencil resolve is core in Vulkan 1.2. `supportedDepthResolveModes` must include sample zero; MIN, MAX and average are optional. https://docs.vulkan.org/refpages/latest/refpages/source/VkPhysicalDeviceDepthStencilResolveProperties.html
- [V] Karis: weighting each sample by `1 / (1 + luma)`, summing, and dividing by the weights keeps one bright sample from dominating an under-sampled average, and changes luminance only. http://graphicrants.blogspot.com/2013/12/tone-mapping.html
- [V] MJP: a linear HDR resolve lets bright samples dominate; tone-mapping each sample first changes the look. Every GPU he tested ran a custom resolve slower than the hardware one. https://therealmjp.github.io/posts/msaa-resolve-filters/
- [S] A project found the weight must use exposed luma: on unexposed values a sun disc in the hundreds got 1/500 weight and left the bloom. https://github.com/HexPerson/HexEngine/pull/6 (search summary). Our Scene Target is pre-exposed with the sun disc capped at 32,768 ([hdr-output.md](../design/hdr-output.md)), so luma is already in exposed units.
- [calc] RGBA16F at 1920x1080 is 16.6 MB per sample, so 4x is 66 MB of colour, and about the same for D32S8 (8 bytes padded). At 3840x2160, 4x colour is 265 MB. Memory and ROP bandwidth grow with the count; shading cost stays near one invocation per pixel.
- [S] We found no vendor benchmark of 4x MSAA with dense A2C foliage on NVIDIA; single-project numbers are not worth repeating. Slice 17 measures its own.

**For us**
- [A] Offer 2x only where the device lists it; query `vkGetPhysicalDeviceImageFormatProperties` for the real format, usage and count (colour, D32S8, sampled), not the limits alone. Fall back 4x to off.
- [A] Resolve HDR colour in a compute pass with the Karis weight `1 / (1 + luma)` in pre-exposed units, then divide by the summed weights. It is a 4-tap loop. It targets the edge that matters most here: dark leaves against a bright sky. If it costs more than 0.1 ms at 1080p on the local GPU, fall back to the render-pass average resolve.
- [A] Resolve before everything else reads it: bloom, the exposure histogram and the final pass see the resolved target. The histogram counts resolved pixels, not samples.
- [A] Hi-Z: the pyramid is a MIN reduction under reversed Z, so the right depth resolve is MIN (the farthest sample), which never claims an occluder the pixel does not fully have. Sample zero can leak at silhouettes. Let the first `hiz-build` level read the multisampled depth and take MIN over the samples (a `Texture2DMS` load), so no depth-resolve mode is needed. A pass that needs a single-sample depth uses the render-pass MIN resolve when advertised, else sample zero.
- [A] Foliage never feeds the pyramid ([rendering.md](../design/rendering.md#gotchas-we-design-around)); only solid passes do.
- [A] On lavapipe CI, run 4x only, behind the format query; goldens stay single-sample.

## Choices this drives

- **A2C:** masked materials only, at 2 or more samples, with Golus's `fwidth` sharpening and Castaño mips; 1 sample keeps the dithered `discard`. No hashed alpha (patent).
- **Fade:** keep the noise `discard` for Detail Level fades in both modes; revisit the design line that A2C replaces it.
- **Colour resolve:** compute, Karis-weighted in pre-exposed units, before bloom and the histogram; fall back to the average resolve if the cost is over 0.1 ms.
- **Depth:** Hi-Z mip 0 takes MIN over the multisampled depth; no reliance on `VK_RESOLVE_MODE_MIN`. Single-sample consumers use MIN if supported, else sample zero.
- **Quality option:** Off, 2x (listed only if the device does), 4x; the format query decides.
- **Not found:** Golus's article text (403), a vendor figure for A2C cost, Mesa's own sample-count table.
