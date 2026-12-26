# Coasts and rivers from orbit: Reference Set

Researched 2026-12-23 for W1c, the view from 400 km. Part of the [Worlds research index](index-worlds.md). Tags: [S] read in the source, [C] calculated, [P] measured on uncalibrated photographs, for ranges only, [W] a non-primary page.

## Findings

- Straight down from 400 km at 65 degrees, the picture is 906 x 510 km and the limb is out of it. A rendered pixel (67% to 1080p) covers 704 m, an output pixel 472 m [C].
- Haze decides the colours: it adds light and dims the ground, most in blue. Forest is about five times as bright as the Baltic at the ground and 1.5 times from orbit [C from S].
- Rivers narrower than about a kilometre are lines at best. Sediment and shallows colour coasts, not the open sea.
- The sun's glint is a broad glow, not a sparkle. With the sun 28 degrees high its centre lies 546 km away, just outside the picture [C].

## Reflectances

MODIS MOD09A1, 8-day surface reflectance, medians of 81 pixels of 500 m, summer 2020, from the [ORNL DAAC web service](https://modis.ornl.gov/data/modis_webservice.html) [S]. One place and one date each: an example, not a mean of its kind.

| Surface | 645 nm | 555 nm | 469 nm |
| --- | --- | --- | --- |
| Conifers, Finland (61.85 N, 24.29 E) | 0.027 | 0.042 | 0.014 |
| Rainforest, Brazil (2.61 S, 60.21 W) | 0.028 | 0.046 | 0.019 |
| Meadow and fields, Germany (53.2 N, 8.5 E) | 0.053 | 0.062 | 0.030 |
| Rock desert, Algeria (23.3 N, 5.5 E) | 0.211 | 0.146 | 0.090 |
| Sand desert, Libya (28.55 N, 23.39 E) | 0.470 | 0.326 | 0.182 |
| Snow, Greenland (72.58 N, 38.46 W) | 0.951 | 0.964 | 0.975 |
| Baltic Sea (57.0 N, 19.5 E) | 0.002 | 0.009 | 0.006 |
| Mediterranean (38.0 N, 6.0 E) | about 0 | about 0 | 0.013 |
| The Moon's disk, 7 degrees from full, at 665, 554 and 466 nm | 0.124 | 0.098 | 0.082 |

The Moon is from the ROLO model, [Kieffer and Stone 2005](https://iopscience.iop.org/article/10.1086/430185/pdf), table 4 [S]. That near to full it is brighter than its ground under a slanting sun.

A desert as a whole is 0.263, 0.182, 0.108: one part of the sand above to four of the rock [C]. About a fifth of Earth's deserts is sand ([National Geographic](https://education.nationalgeographic.org/resource/deserts-explained/)) [W].

`LiquidKind.Water`'s deep water is 0.006, 0.033, 0.075 as drawn [C]: a coast's, about four times the Baltic's brightness. No sourced value was found for fair-weather cumulus. On the Volga photograph cloud is about 25 times and steppe about 9 times the open sea [P].

## Haze and glint

Earth's air as `AtmosphereDesc.Earth` has it, sun 28 degrees high, one scattering [C]:

| | Red | Green | Blue |
| --- | --- | --- | --- |
| Reflectance added, straight down | 0.021 | 0.041 | 0.087 |
| Ground light let through, straight down | 0.94 | 0.87 | 0.76 |
| Reflectance added, 60 degrees off, away from the sun | 0.065 | 0.125 | 0.256 |

A many-scattering calculation gave 0.095 in blue straight down, at sun 30 degrees [C]. Glint: Cox and Munk's slopes, 0.003 + 0.00508 U in all, [quoted here](https://arxiv.org/pdf/2210.05456) [S second-hand], give a half-brightness radius of 90 to 660 km from 400 km up [C].

## Widths

| | Rendered pixels | Output pixels |
| --- | --- | --- |
| 400 m, the Rhine near the Dutch border [W] | 0.6 | 0.8 |
| 1 km | 1.4 | 2.1 |
| 15 km, the Amazon's main channel at its mouth [W] | 21 | 32 |

Rivers and streams cover 0.58 ± 0.06% of ice-free land (Allen and Pavelsky 2018, [data](https://zenodo.org/records/1269595)) [S, abstract].

## Photographs

All are public domain by their own file pages. NASA's [media guidelines](https://www.nasa.gov/nasa-brand-center/images-and-media/) ask that NASA be named as the source. Its logos are not public domain, so none are shown here. The photographs stay outside the repository. Missing: a clear temperate coast straight down.

| File | Shows | Author | Licence | Source |
| --- | --- | --- | --- | --- |
| `orbit-coast/orbitcoast_nearnadir_NASA.jpg` | Desert coast from about 420 km, near nadir: brown land, cumulus field with a sharp edge, broad grey glint on the sea | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS-64_Chubut_Province,_Argentina.jpg) |
| `orbit-coast/orbitcoast_nearnadir_AstronautphotographISS00.jpg` | Close view (180 mm) of a delta coast: brown-green fields, thin pale beach, grey glinting sea with a sediment swirl | NASA, ISS009-E-09985 | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:Ebro_River_Delta,_Northeastern_Spain_(4687).jpg) |
| `orbit-coast/orbitcoast_nearnadir_NASA-2.jpg` | Desert coast and gulf: tan land, green-turquoise turbid water turning dark blue; station hardware at the top right | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS-64_Colorado_River_Delta_and_Gulf_of_California,_Mexico.jpg) |
| `orbit-coast/orbitcoast_nearnadir_NASAEarthObservatoryimag.jpg` | Landsat 8 natural colour (not a hand-held photograph), nadir: green forest, estuaries, pale sediment into blue sea; contrast stretched by the publisher | NASA Earth Observatory, Joshua Stevens; Landsat data: USGS | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:Guineabissau_oli_2018137_lrg.jpg) |
| `orbit-coast/orbitcoast_oblique_NASA.jpg` | Oblique: lagoon and barrier coast, land dark blue-grey through haze, water bright in the glint | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:Aerial_view_of_Lagoa_dos_Patos_and_Gua%C3%ADba_river_from_the_International_Space_Station,_in_2019.jpg) |
| `orbit-coast/orbitcoast_oblique_AstronautphotographISS06.jpg` | Oblique with limb: green mountainous islands, sea silver in the glint, scattered cloud | NASA, ISS062-E-44814 | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS062-E-44814_Mediterranean_Sunlight.jpeg) |
| `orbit-coast/orbitcoast_oblique_NASA-2.jpg` | Oblique with limb, low sun: Baltic coasts dark, water gold in the glint | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS-40_Coastlines_of_the_southern_Baltic_Sea.jpg) |
| `orbit-coast/orbitcoast_oblique_NASA-3.jpg` | Oblique with limb: England and the Channel coasts, green-blue land, broad glint | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS-65_English_Channel_and_North_Sea_sunglint.jpg) |
| `orbit-river/orbitriver_forest_InternationalSpaceStatio.jpg` | Near nadir: brown braided river through blue-hazed green plain, small cumulus | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS006-E-40980_Paran%C3%A1_Delta.jpg) |
| `orbit-river/orbitriver_forest_AstronautphotographISS06.jpg` | Close view (400 mm): green forest and fields, river silver in the glint | NASA, ISS069-E-25553 | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:Bends_of_the_Alabama_River_(153384).jpg) |
| `orbit-river/orbitriver_forest_EarthScienceandRemoteSen.jpg` | Near nadir: sandy braided river in dark blue-green land, thick haze lowers contrast | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS038-E-46781_-_View_of_India.jpg) |
| `orbit-river/orbitriver_forest_NASAExpedition16.jpg` | Near nadir: rainforest coast, river delta with brown sediment plumes, cumulus over the hills | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:Golfo_de_Urab%C3%A1_y_delta_del_Atrato.JPG) |
| `orbit-river/orbitriver_dry_AstronautphotographISS04.jpg` | Near nadir: green delta in tan steppe, sediment into a green-blue sea, dense cumulus field | NASA, ISS048-E-63048 | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS048-E-063048_lrg_(Volga_Delta).jpg) |
| `orbit-river/orbitriver_dry_NASA.jpg` | Near nadir: orange desert with a near-black river and reservoir | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS-40_Egypt%27s_Nile_River_and_Lake_Nasser.jpg) |
| `orbit-river/orbitriver_dry_NASAExpedition29crewmemb.jpg` | Snow-covered delta and forest hills against a dark blue lake: snow against water | NASA | Public domain | [Commons](https://commons.wikimedia.org/wiki/File:ISS-29_Snowfall_on_the_Selenga_River_Delta,_Russia.jpg) |
