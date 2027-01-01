# Banners

Status: built (M4 slice B12) · Packages: `CaelithasEngine.Procedural` (`Banners/`), `CaelithasEngine.Animation` (`ChainPlan`). How cloth swings: [swinging-chains.md](swinging-chains.md).

`BannerGenerator` makes cloth fixed along its top, on a beam, or along its side, on a pole: a banner, a flag, a pennant. A `BannerRecipe` sets size, taper, points, folds, colour, bands with straight or waved edges, and how many strips of bones it has. The result has a mesh, a `Skeleton` and the strips' names, which a `ChainPlan` takes as they are:

```csharp
BannerBundle banner = new BannerGenerator().Generate(recipe, context);
var plan = new ChainPlan { Chains = [.. banner.Strips.Select(strip => new Chain(strip.Bones, strip.Tip))], IsLinked = true, Joint = wool };
```

- **Starting patterns** in `Banners`: plain ones of our own, nobody's arms and no country's flag. A single waved bar on plain cloth, the first draft, is a real family's (the reference photographs show it).
- **A Sheet for every stretch between two bands** ([shapes.md](shapes.md#sheets)), edge to edge with the same columns: a band's edge is sharp at every Detail Level, without a texture of its own.
- **A rod in the hem** is a heavier last joint: seven times the `Mass`, and so a seventh of the `Air`. It keeps a banner straight below, as real ones are.
- **Real wind is too much for a pattern:** at 7 m/s cloth fixed along its top streams nearly level [calc]. The sample hands its banner half of the wind, so that one sees what is on it.
- **In the sample** it hangs with the wall and the tower, red with two lines (maintainer, 2026-12-30), on a mast in the tower's high corner (`HomeBanner`), not on a beam from the wall as first planned: the wall that is left faces away from the start, and there the tower hid it.
- **One side only:** its material is `DoubleSided`, and `Foliage` lets light through it.
- **Folds are modelled,** two or three soft ones that deepen from the fixed edge; the chains bend them along.

**Far away** the sample's banner swings every second Frame from 25 m on, and hangs as it was beyond 90 m, so its shadow rests too. Two Frames of 1/30 s are just the 8 steps chains take at once, so of longer Frames it skips none, or it would swing in slow motion. Below 15 Frames a second all chains do.
