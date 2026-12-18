# Solar System weather: detail tables, sources and Reference Set candidates

Companion to [solar-system-weather.md](solar-system-weather.md). Legend as there. No image was downloaded. NASA NSSDC fact sheets for Mars, Venus and Earth timed out on 2026-12-18 during review; the Moon and Mercury sheets loaded. Untagged cells are `[M]`.

## 1. Airless and thin-air bodies

| | Moon | Mercury | Io | Europa | Enceladus | Triton | Pluto |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Gravity m/s² | 1.62 [V] | 3.70 [V] | 1.80 | 1.31 | 0.113 | 0.78 | about 0.6 (6% of Earth) [V] |
| Pressure | about 3e-10 Pa at night [V] | below 5e-10 Pa [V] | patchy SO2, up to about 1e-3 Pa near plumes | thin O2 [V] | plume only | about 1-2 Pa N2 | about 1 Pa (0.65-2.4 Pa across seasons) [V] [arXiv 2410.04595](https://arxiv.org/pdf/2410.04595) |
| Surface T | equator 95-390 K [V]; polar craters under 40 K | sunward 590-725 K, mean 440 K [V]; shaded polar craters about 90 K, water ice found by MESSENGER [V] [NASA](https://science.nasa.gov/mercury/facts/) | 90-130 K away from hot spots [V]; lava 1700-2000 K [V] | 50-130 K | 75 K mean, 145 K at the south polar fractures | about 38 K | mean about 41 K, 33-47 K [V] [NASA](https://science.nasa.gov/dwarf-planets/pluto/facts/) |
| Rotation | 27.3 d, locked [V] | 58.6 d, 3:2 resonance, solar day 176 d [V] | 1.77 d locked | 3.55 d locked [V] | 1.37 d locked | 5.88 d retrograde | 6.39 d (153 h) retrograde [V]; NASA quotes the tilt as 57 degrees, about 120 in the obliquity convention |
| Wind | none | none | plume gas only | none | plume jets | thin N2; plume streaks give winds at 8 km [V] | dune-forming winds out of Sputnik basin [V] |
| Clouds / haze | none | none | none; SO2 frost | none | none | thin haze | haze layers above 200 km [V] |
| Precipitation | none | none | plume fallout, SO2 snow | frost | plume fallout, tens of metres of snow | N2 frost | N2/CH4 frost, bladed methane terrain |
| Lightning | none (dust levitation only) | none | auroral and plume discharges, not lightning | none | none | none | none |
| Liquids | none | none | **lava lakes**: Loki Patera about 180 km across [V]; at least 40 lava lakes (Juno JIRAM) [V] [arXiv 2410.10688](https://arxiv.org/pdf/2410.10688) | ocean under 15-25 km of ice [V] [NASA](https://science.nasa.gov/jupiter/jupiter-moons/europa/europa-facts/); plumes possible, not confirmed [V] | south polar ocean; jets about 250 kg/s total | none at the surface | N2 glacier in Sputnik Planitia, convection cells 20-35 km wide [V] [arXiv 1903.05571](https://arxiv.org/pdf/1903.05571) |
| Notable | regolith, ice in permanent shade | exosphere tail, hollows | Pele plume 300-460 km [V]; about 400 active volcanoes | chaos terrain, ridges | tiger stripes, E ring | plumes 8 km tall, dark streaks [V] | seasonal N2 and CH4 migration |

## 2. Gas giants (context only)

| | Jupiter | Saturn | Neptune |
| --- | --- | --- | --- |
| Reference level | 1 bar, g 24.8 m/s² | 1 bar, g 10.4 | 1 bar, g 11.2 |
| Winds | up to 539 km/h at the equator [V] [NASA](https://science.nasa.gov/jupiter/jupiter-facts/); Great Red Spot rim 360-440 km/h | about 500 m/s at the equator [V] [NASA](https://science.nasa.gov/saturn/facts/); north polar hexagon about 30,000 km across, its jet about 322 km/h (90 m/s) [V] | more than 2,000 km/h (about 560 m/s), the windiest planet [V] [NASA](https://science.nasa.gov/neptune/neptune-facts/); Great Dark Spots appear and vanish [V] |
| Clouds | NH3 ice about 0.5 bar, NH4SH, water below | similar, deeper, more haze | CH4 cirrus above |
| Lightning | confirmed (Voyager, Galileo, Juno) | confirmed (Cassini storms) | not detected |
| Notable | belts, zones, polar cyclone clusters | 30-year giant storms | tilted, offset magnetic field |

## 3. Myths against measurements `[M]` unless tagged

| Fiction | Reality |
| --- | --- |
| Mars storms rip rovers and tents | Peak wind 20-30 m/s at around 600 Pa is a light breeze in force; the harm is dust |
| Mars sky is red | Butterscotch at noon; blue near the sun at sunset |
| Venus has lightning storms and acid or lava rain at the ground | Surface wind about 1 m/s [V]; acid virga evaporates high up; lightning disputed [S] |
| Titan has thick rain daily | Methane rain is rare and local; Titan's year is 29.5 Earth years |
| Titan is as dark as night | Surface light is about 1/1000 of Earth daylight; roughly Earth twilight |
| Io is red lava everywhere | Mostly yellow-white-orange sulphur and SO2 frost; ground 90-130 K [V] |
| Europa shows geysers constantly | Plume detections are marginal and disputed [V] |
| Pluto has strong winds | 1 Pa air [V]; a 10 m/s wind has about 1e-5 of Earth's force [calc] |
| Giant-planet storms are on the surface | They are in cloud tops near 1 bar; there is no surface |

## 4. Licence rule

- **Repository rule:** Reference Set photos are CC0 or public domain only (`docs/research/README.md`).
- **NASA:** content is "generally not subject to copyright in the United States", should credit NASA, and third-party material is marked and excluded [V] [NASA guidelines](https://www.nasa.gov/nasa-brand-center/images-and-media/). Logos and identifiable people need permission [V].
- **JPL:** images "may be used for any purpose without prior permission" with special cases, but Caltech makes no statement on copyright ownership [V] [JPL policy](https://www.jpl.nasa.gov/jpl-image-use-policy/). That is permissive, not formally public domain; the maintainer should rule whether JPL-hosted images meet the CC0/PD rule.
- **ESA:** images are CC BY-SA 3.0 IGO where stated (commercial use allowed, with attribution and share-alike on adaptations) or the ESA Standard Licence (educational and informational use) [S]. Neither is CC0 or PD, so ESA images are out under the repository rule, not because they forbid commercial use.
- **Third parties:** Soviet Venera panoramas, JAXA Akatsuki, University of Arizona (HiRISE, Huygens DISR), ASU (LROC) and citizen-processed JunoCam images each need their own licence check.

## 5. Candidate image collections per body

| Body | Where to look | What to capture |
| --- | --- | --- |
| Earth | [NASA Earth Observatory](https://earthobservatory.nasa.gov/images); [NASA image library](https://images.nasa.gov/) | cloud types, hurricane, ocean colour, dust plume |
| Mars | [Photojournal](https://photojournal.jpl.nasa.gov/) (JPL rule above); HiRISE (University of Arizona, check); [Perseverance raw images](https://mars.nasa.gov/mars2020/multimedia/raw-images/); Phoenix [PIA11200](https://www.jpl.nasa.gov/images/pia11200-lidar-measurements-of-snow-falling-from-martian-clouds/) | dust devil tracks, 2018 storm, sky at noon and sunset, polar cap |
| Venus | Photojournal; Magellan radar; Venera (Soviet, not NASA: exclude); Akatsuki (JAXA, check) | cloud deck |
| Titan | Photojournal; Huygens panorama (ESA/NASA/JPL/University of Arizona, check); Cassini RADAR swaths | seas, dunes, haze limb, channels |
| Moon | [LROC](https://www.lroc.asu.edu/) (ASU, check); [Project Apollo Archive](https://www.flickr.com/photos/projectapolloarchive/) (check) | regolith, shadow colour, terminator |
| Mercury, Io, Europa, Enceladus, Triton, giants | MESSENGER, Galileo, Juno, Cassini, Voyager via Photojournal | craters, plumes, chaos terrain, tiger stripes, cloud bands |
| Pluto | New Horizons via Photojournal and [pluto.jhuapl.edu](https://pluto.jhuapl.edu/) (check) | Sputnik cells, haze layers |

Read the licence on each image page and record it as Provenance before use.

## 6. Primary and secondary sources

- NASA NSSDC fact sheets: [Mars](https://nssdc.gsfc.nasa.gov/planetary/factsheet/marsfact.html), [Venus](https://nssdc.gsfc.nasa.gov/planetary/factsheet/venusfact.html) `[V]` by the author; [Moon](https://nssdc.gsfc.nasa.gov/planetary/factsheet/moonfact.html), [Mercury](https://nssdc.gsfc.nasa.gov/planetary/factsheet/mercuryfact.html) `[V]` in review; Earth and others not reached.
- Mars discharges: Chide et al. 2025, "Detection of triboelectric discharges during dust events on Mars", Nature 647, 865-869, https://doi.org/10.1038/s41586-025-09736-y `[S]` (abstract via search; page behind a login); [CNRS release](https://www.cnrs.fr/en/press/electric-discharges-detected-mars-first-time) `[V]`.
- Venus lightning: Lorenz et al. 2019, GRL, https://doi.org/10.1029/2019GL083311 (Akatsuki LAC, 16.8 h, no flash) `[S]`; Takahashi et al. 2021 (one candidate flash) `[S]`; George et al. 2023, GRL, "Non-lightning-generated whistler waves in near-Venus space" `[S]`; Malaspina et al. 2026, JGR Space Physics, reported at https://www.colorado.edu/today/2026/12/07/does-hellish-venus-have-lightning-scientists-zap-50-year-old-theory `[S]`; NO constraint [arXiv 2510.00973](https://arxiv.org/pdf/2510.00973) `[S]`.
- Venus winds: Sanchez-Lavega et al. 2017, Space Sci. Rev. 212 `[V]`; Read and Lebonnois 2018, Annu. Rev. 46 `[V]`; Lorenz 2016 near-surface compilation `[S]`.
- Titan: Mastrogiuseppe et al. 2014, GRL 41, 1432-1437, https://doi.org/10.1002/2013GL058618 `[S]`, depth also on [ESA](https://www.esa.int/Science_Exploration/Space_Science/Cassini-Huygens/Profile_of_a_methane_sea_on_Titan) `[V]`; Poggiali et al. 2016, GRL, https://doi.org/10.1002/2016GL069679 (Vid Flumina canyons) `[S]`; Hayes 2016, https://sseh.uchicago.edu/doc/Hayes_2016.pdf (liquid on 1.1% of the surface) `[S]`; [NASA Titan facts](https://science.nasa.gov/saturn/moons/titan/facts/) `[V]`; Charnay et al. 2015 and Stahler et al. (arXiv) `[V]` by the author.
- Mars dust storms: Shirley et al. 2020, JGR Planets, https://doi.org/10.1029/2019JE006077 (14 storms in 13 of 30 Mars years) `[S]`; Shirley 2015, Icarus (about one year in three) `[S]`; [arXiv 1906.00963](https://arxiv.org/abs/1906.00963) (2018 onset) `[V]`; Guzewich et al. 2019, GRL, https://doi.org/10.1029/2018GL080839 (tau 8.5 at Gale) `[S]`.
- Mars devils and snow: Hueso et al. 2023; Toledo et al. 2023; Newman et al. 2021; Lorenz (arXiv 1910.14135); Whiteway et al. 2009; Hayne et al. 2012; Alsaeed and Hayne 2022 `[V]` by the author via search.
- Pluto, Triton, Io: arXiv 1903.05571, 2410.04595, 2410.10688, 2410.10686 `[V]` by the author.
- Earth records: WMO Barrow Island gust 113.3 m/s; about 44 flashes/s globally (Christian et al. 2003, NASA OTD) `[V]` by the author.
