# Exposure by the open light

Status: built (the curve N9c, the low sun's and bright ground #451) · Package: `CaelithasEngine.Rendering` · Code: `AutoExposure.CompensationCurve`, `AutoExposure.LowSunCurve`, `AutoExposure.Landscape`, `ExposureMeter`

How a scene's level against the open light, and the sun's altitude, move the exposure off Middle Grey: a forest's shade stays shade, a sunrise keeps its colours, and salt and snow look bright by day. The meter itself is in [exposure.md](exposure.md), nights with fires in [exposure-at-night.md](exposure-at-night.md).

## The compensation curve

Since N9c. A luminance meter renders a 10% and a 90% grey scene alike (Frostbite), so a forest whose shade gets 1 to 5% of open light meters to the same grey as the meadow outside, and nothing reads as shade ([nature-forest-light.md](../research/nature-forest-light.md#3-exposure)). `AutoExposure.CompensationCurve` gives stops of compensation against the scene's level, linear between rising points and flat past the ends, after Unreal's Exposure Compensation Curve and HDRP's Curve Mapping. Unreal's x is the scene's absolute EV100, which would darken open ground at twilight and leave a forest at noon at grey; ours is relative, as Ghost of Tsushima exposes for the light rather than the scene (Patry 2021). The Atmosphere's sky-ambient pass writes, beside the first View's harmonics (`AmbientLight.sh[0].w`), what a white surface on open level ground shows under the direct light and the sky above, pre-exposed; the exposure pass copies it after the bins, so it arrives with the histogram. The scene's level is `meanLog2 − log2(0.18 · open)`, the band's mean against a grey card in that light, at any hour: about 0 for open ground with sky in view (+1 over the noon test scene), −0.85 looking down at grass of albedo 0.1, a few EV below in a forest. Splitscreen Views share the histogram, and the open light is the first View's. Both sides are pre-exposed alike, so the level does not move with the exposure, and the curve's slopes lie within ±1 stop per EV, so a brighter scene never meters darker and the meter's lean of up to 0.12 EV cannot make it hunt. Without an Atmosphere there is no open light, and the curve gives 0. Empty by default, so the light step keeps its linear metering; `ExposureTests` checks that a curve of slope 1, an incident meter, puts a grey card under noon's sun and sky at grey whichever way the camera looks.

## The Landscape preset

`AutoExposure.Landscape` is the record for open land under an Atmosphere: the defaults with a curve of `(−5, −1.5), (−1, 0), (0.5, 0), (2, 1)` and at a low sun `(−5, −1.5), (−1, 0), (0, 0), (2, −1.75)`. The sample uses it:

- Around 0, open ground meters at grey, in the sun or in a cloud's shadow, 1 to 2 EV below the open light.
- Below that the picture darkens by three eighths of what the scene does, to 1.5 stops under grey inside the forest, 5 EV below: between Zone III and IV, where Adams put landscape shadows. Half a stop brighter, the haze between the trunks turns milky on Low. N9c's `(−2, −2), (0, 0)` took 2 stops off a band that already left out the darker 60%, so the floor lay 2.3 to 2.7 stops under grey (#248).
- Above 0 at a low sun, the sky and the clouds are bright and the ground is not lit yet. The exposure goes with the sky, so a sunrise keeps its colours and only the sun is white; with an empty curve the sun's glitter on the sea clips too.
- Above 0.5 by day is bright ground, and it shows up to a stop over grey (below).
- **Anime** has its own curves in the sample, `(−5, −1.5), (−2, −1.9), (0, −0.3)`, at a low sun with `(2, −1.75)` after it: its tone curve has almost no shoulder, so in a cloud's shadow the exposure stays near the open light's, or the sunlit clouds would show as flat white.

## A low sun or bright ground

Since [#451](https://github.com/ShyRed/CaelithasEngine/issues/451). One curve all day darkened salt at noon to 0.07 of white, where mud beside it shows at 0.17: ground of reflectance 0.6 lies log2(0.6 / 0.18) = 1.7 EV above a grey card in the open light. So does the land alone at sunrise + 8 min, 1.9 EV, though it is dark. That is why there are two curves, `CompensationCurve` by day and `LowSunCurve` while the sun stands under `LowSunAltitude`, blended up to `HighSunAltitude`. No brightness in the picture tells the two apart, and what the sky shows changes with the view and its clouds. The sun's altitude does, the same whichever way the camera looks. It is the first View's at its camera, where the open light is worked out too, so a flight from orbit to the ground doesn't jump. It costs nothing on the GPU. 8° is the most the sun reaches 45 minutes after sunrise at the sample's 40° north, in any season. The blend's slopes stay within ±1 stop per EV, as both curves' do.

**How bright, by day.** A meter shows snow as grey, and photographers open up for it: [Canon](https://www.usa.canon.com/learning/training-articles/training-articles-list/photographing-snow) names a third to 2 stops and [a photographer](https://www.blog.jimdoty.com/?p=36147) about 2, to be tried from 1 to 3 (both read only in a search engine's summary). Metering the light instead of the picture would show it as white as it is ([Narkowicz 2016](https://knarkowicz.wordpress.com/2016/01/09/automatic-exposure/)), but it leaves the look of a forest or a cloud's shadow to chance. So the curve goes part of the way, only above 0.5 EV, which leaves meadows and mud alone. Shares of white, the ground's median in the lowest third, linear; the photographs' tone curves are unknown, so they are a guide:

| Ground, by day | One curve all day | At grey | Built | Photograph |
| --- | --- | --- | --- | --- |
| Salt, reflectance 0.6 | 0.07 | 0.19 | 0.30 | 0.30 (Lake Abert, USGS) |
| Sand, 0.35 | 0.13 | 0.18 | 0.22 | 0.10 (Algodones, morning) |
| Snow, 0.8 | 0.15 | 0.20 | 0.36 | none yet |
| Mud | 0.17 | 0.18 | 0.18 | 0.26 (Lake Mead, from above) |

The first column was held up by the sample's clamp at EV100 16, else sand and snow would have been darker still.

**Known limit:** bright ground under a sun that never climbs, such as snow in a polar winter, is exposed as at sunrise. At 8° it shows up to 1.75 stops under grey, 0.05 of white. A game sets lower altitudes there.
