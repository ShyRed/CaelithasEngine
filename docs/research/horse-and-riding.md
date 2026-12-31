# A horse, its movement, and riding

Date: 2026-12-31. Question: what does M4's slice B9 need to know to make a horse, a Seat and riding? The plan is [m4-horse.md](../plans/m4-horse.md). Deer and horses in general: [creature-generators.md](creature-generators.md).

Tags: [V] read at the source; [S] from a search summary; [C] calculated; [A] our judgement. The pictures and films were looked at one by one. Licence lines are no legal advice.

## Answer in short

- **No recording of a whole horse that may ship was found.** The one good set, PFERD, is for non-commercial research only and may not be passed on.
- **Muybridge's plates are the way out:** walk, trot, canter and gallop from the side, 10 to 24 pictures each, in the public domain, before a grid of 5 cm, timed by a chronograph.
- **A horse is our deer plan with other numbers:** from joint to joint its shanks are 16% (fore) and 8% (hind) shorter than the hind's.
- **A trial of tracing holds** (section 3): walk and canter follow the plates within about 2 cm.
- **Its back hardly bends:** about 9 degrees in a canter, and the pelvis tilts by 15. Three trunk bones do.
- **The rider's hips follow the horse,** a little late, and the rest of the body calms it.

## 1. The body

| Bone, share of the withers' height | Horse [C] | Avar horse of about 1.40 m [V] | Our hind's plan [C] | Horse against hind |
| --- | --- | --- | --- | --- |
| Humerus | 0.216 | – | 0.202 | +7% |
| Radius | 0.243 | 0.23 | 0.252 | −3% |
| Metacarpus | 0.164 | 0.156 | 0.230 | −29% |
| Femur | 0.286 | – | 0.286 | 0 |
| Tibia | 0.253 | 0.24 | 0.316 | −20% |
| Metatarsus | 0.191 | 0.184 | 0.286 | −33% |

The first column turns round the factors by which archaeologists reckon height from greatest bone length ([open book](https://www.sidestone.com/openaccess/9789464263350.pdf) [S]); the second is [one grave find](https://pmc.ncbi.nlm.nih.gov/articles/PMC8868351/), not fully grown. Living horses, marker to marker: radius 368 mm at 148 cm ([arXiv 1108.3980](https://arxiv.org/pdf/1108.3980) [V]), so 0.25. **The last column misleads for the shanks:** the hind's are from joint to joint, with carpus or tarsus in them, and the bones are bare. Measured alike on plate 574 a horse has 0.193 from carpus to fetlock against 0.23, and 0.262 from hock to fetlock against 0.286 [C]. Its thigh and shin fit the plate as 0.245 and 0.30, not as bare bones.

- **Black Forest horse:** mares 148 to 156 cm, stallions to 160, 500 to 600 kg ([Wikipedia](https://en.wikipedia.org/wiki/Black_Forest_Horse) [S]). So about 150 kg at 1 m of height, where the hind has 80 [C].
- **Head and neck** are about 10% of the mass, the neck alone 6% ([Dunbar and others 2008](https://pmc.ncbi.nlm.nih.gov/articles/PMC2768006/) [V]).

**What `AnimalPlan` lacks** (read in the code, 2026-12-31):

| Missing | Why it matters | Who else uses it |
| --- | --- | --- |
| A hoof joint: pastern and hoof are one rigid foot | In stance the fetlock sinks while the hoof lies flat. The fetlock turns by 58 to 62 degrees walking and 77 to 79 trotting, the coffin joint by 46 ([1](https://doi.org/10.3390/vetsci9090456), [2](https://www.researchgate.net/publication/6443307_3D_kinematics_of_the_interphalangeal_joints_in_the_forelimb_of_walking_and_trotting_horses) [S]) | Every hoofed animal near by |
| The right leg's own phase: it is fixed at half a stride after the left, in #660 too | Canter and gallop have a leading leg | Hinds that gallop, dogs, a limp |
| Legs on a trunk that bends: the data allows more trunk joints, no plan has tried | Pelvis and loins in a canter | Cats, dogs |
| Hair as strips | Mane, tail, fetlocks | Cow's tail, donkey's brush, lion, beard |

## 2. How it goes

| | Walk | Trot | Canter | Gallop |
| --- | --- | --- | --- | --- |
| Speed, m/s | 1.48 by choice ([S](https://journals.biologists.com/jeb/article-abstract/203/14/2195/8468/)) | 3.29 by choice (the same [S]) | 4.4 ridden [V, a] | 9 [S, b]; a racehorse 15 [S, c] |
| Stride | 1.8 m ([earlier note](creature-generators.md#walk-and-gait)) | 2.2 m at 3.1 m/s [C, d] | 2.6 m in 0.59 s [C, a] | 4.4 m [C]; 6.9 m |
| Share on the ground | 0.61 [V, e] | 0.44 [V, d, e] | Fore 0.46 to 0.49, hind 0.54 [C, a] | Fore 0.27, hind 0.29 [S, b] |
| Landings, share of the stride | Hind, fore of that side, other hind, other fore: a quarter apart [V, f] | Diagonal pairs, half apart | Hind 0, then a diagonal pair 0.25, leading fore 0.5; 1 to 15% in the air [V, g] | Four, each by itself |
| Withers up and down, cm | 7 | 9 | 18, at 5.8 m/s [V, h] | – |
| Trunk's pitch, degrees | 6 | 2 | 8 [V, h] | – |
| Back bends, pelvis pitches, degrees | 4; 7 | 6; – | 9; 15 to 16 [V, i] | – |

a [Ten horses, 2023](https://knowledge.lancashire.ac.uk/id/eprint/47003/1/Animals%20LSG.pdf) · b [Witte 2006](https://journals.biologists.com/jeb/article/209/21/4389/16347/) · c [Annie G., V&A](https://collections.vam.ac.uk/item/O1411840/annie-g-with-jockey-031-photograph-muybridge/) · d [arXiv 1108.3980](https://arxiv.org/pdf/1108.3980) · e [Gait classification](https://pmc.ncbi.nlm.nih.gov/articles/PMC7576586/) · f [Timing of footfalls](https://knowledge.lancashire.ac.uk/id/eprint/44582/1/animals-12-03053.pdf) · g [Clayton, USDF](https://www.usdf.org/EduDocs/The-Horse/Canter_Oddities_Illusions1.pdf) · h [Dunbar 2008](https://pmc.ncbi.nlm.nih.gov/articles/PMC2768006/), three horses · i [Egenvall 2023](https://pmc.ncbi.nlm.nih.gov/articles/PMC10698108/), on a circle, no rider.

**A canter pitches once a stride;** walk and trot rise twice. `GaitDriver` knows only the second, so a calculated canter needs new code as well.

## 3. Recorded movement

| Set | What is in it | Licence | Use |
| --- | --- | --- | --- |
| [PFERD](https://doi.org/10.7910/DVN/2EXONE) 2024 | 5 horses, over 100 markers, C3D and FBX at 240 Hz; walk, trot, canter, rearing. No gallop | Own terms: non-commercial research, "shall not be copied, shared, distributed" [V]. The article alone is CC BY | **None** |
| [Icelandic horses, Utrecht](https://doi.org/10.34894/PEWAK6) 2025 | 15 motion sensors on head, trunk, cannons and hooves, one on the rider's sacrum, 500 Hz; walk, trot, tölt, in hand and ridden. 19 GB in all, single files 55 to 470 MB, `.mat` | CC BY 4.0 [V] | To check curves of hooves and of the rider's hips. No thighs or shanks, no canter |
| [EquiMoves, 425 horses](https://data.mendeley.com/datasets/c24tf9332k/3) 2024 | 28 averaged numbers a horse, with height and speed, walk and trot. CSV, 0.29 MB | CC BY 4.0 [V] | Numbers by height |
| [Muybridge, Animal Locomotion](https://commons.wikimedia.org/wiki/Category:Horse_motion_studies_by_Eadweard_Muybridge) 1887 | Walk, trot, canter, gallop, with and without riders; scans of 9,500 × 7,700, about 4 MB each | Public domain [V] | **To trace** |
| [Quaternius, animals](https://quaternius.com/packs/ultimateanimatedanimals.html) 2021 | Hand-animated horse: walk, gallop and jump, no trot [S]. glTF, FBX | CC0 [V] | To compare against |
| Sketchfab, dozens of horses | Hand-animated, up to four gaits | CC BY by the uploader's word; where the movement comes from is seldom said [V] | None: Provenance |
| Sold sets | Single gaits, such as [one walk for $40](https://www.turbosquid.com/FullPreview/1189944) [S] | Not for passing on as files [A] | None: our repository is public |

**Why the plates work.** The background is threaded every 5 cm, with thicker threads every 50, and a chronograph wrote down the intervals to a thousandth of a second ([Muybridge 1893](https://www.gutenberg.org/files/40215/40215-h/40215-h.htm) [V]); a walk's stride took 12 pictures 0.126 s apart. So lengths, speed and time can be read off. Some plates show front or rear at the same moment. One heavy horse, Hansel, walks (574, 575), canters (615) and gallops (629).



**A film of our own** at 240 pictures a second would be better still, in colour and detail; it needs a horse, its owner's yes and a day.

**What the trial showed** (2026-12-31, thrown away; Hansel's walk and canter on the hind with a horse's legs, 1.5 m high):

| | Plate | Traced, played | Calculated | Published |
| --- | --- | --- | --- | --- |
| Walk: croup, up and down | 8.7 cm | 7.3 | 5.3, the wrong way round | 10 |
| Walk: fore, hind hoof lifted | 16, 9 cm | 17, 9 | 13, 13 | – |
| Canter: chest, up and down | 18 cm | 14 | 11, twice a stride | 18 at the withers |
| Canter: hock at its most bent | 106° | 104° | 86° | – |
| Canter: stride | 2.5 m | 2.5 | 2.5 | 2.6 |

- **How:** about 20 points a picture by eye, then 5 harmonics a stride for the legs in the walk and 4 in the canter, 2 for the trunk. They lie 2 cm off on average. What is quicker than a tenth of a stride is gone, such as the hoof's snap as it lifts; so is half of the withers' small way in the walk.
- **Hooves had to be moved** to stand still: 1 to 4 cm on average, at landing and lifting up to 9.
- **A rigid foot costs** 4 to 5 cm at the fetlock: the hoof joint is needed.
- **The gait can't do it by other numbers:** it lifts withers and croup together, where a horse lifts them in turn.
- **Weak:** the walk's hock bends 17 degrees too far; the head doesn't nod, as Hansel lowers it once over the plate; nothing sways or rolls; Hansel's walk has its fore hoof land just before the hind one across, not a quarter of a stride apart.

**In our way today:** `Cook` knows a stance and footfalls for people only ([limits](../design/clip-import.md#known-limits)).

## 4. The rider

- **Sitting trot:** the pelvis tilts by 13 to 15 degrees as the horse's body goes down, the trunk by about 11 the other way. The seat is deepest a little after the horse is. Hands keep within 15 mm of their place against the bit.
- **Canter:** the pelvis pitches by about 18 degrees, the closest coupling of all. **Walk:** small; the pelvis rolls by about 5.
- **Where:** the rider's weight sits nearly over the horse's own, at about the 14th thoracic vertebra. All from [Clayton and others 2023](https://pmc.ncbi.nlm.nih.gov/articles/PMC10741103/) [V].
- **In a gallop** the rider stands in the stirrups: 8.5 cm up and down where the horse goes 13 ([Horan 2021](https://pmc.ncbi.nlm.nih.gov/articles/PMC8610270/) [V]).
- **Other engines** drive the rider from the horse's bones and pin hands and feet to places on it ([Epic's forum](https://forums.unrealengine.com/t/horse-riding-animation-synchronization/2687582), [a horse pack](https://docs.google.com/document/d/e/2PACX-1vSHHUo_SlGSi_ygJScReeXZG7180TlXgmeLKq6yEzsSf6OdgTA5mMhUNkw4ahpeHeGHeE-fAI4kG6uf/pub) [S]).
- **Horses with a will of their own** in known games go round obstacles by themselves, players say ([S](https://www.thegamer.com/15-mechanics-breath-of-the-wild-copies-from-other-games/)); no talk by their makers was found.

## 5. Ground, bends, slopes

- **Bends:** hooves on grass hold about 0.6 of the weight sideways; below 30 m of radius grip is the limit ([Tan and Wilson 2011](https://pmc.ncbi.nlm.nih.gov/articles/PMC3107634) [S]). At half of that a horse at 4.5 m/s needs 7 m, at 9 m/s 28 m [C]. It leans into the bend: about 5 degrees trotting and 16 cantering on a circle of 9 m across [V, i].
- **Uphill:** 7% slower at a trot on a slope of 11.8% ([Wickler 2000](https://journals.biologists.com/jeb/article-abstract/203/14/2195/8468/) [S]). No limit for steep ground was found.
- **Jolt:** `CharacterVirtual` takes any convex shape. `SetRotation` only sets the turn and tests nothing; `SetShape` can test ([source](https://github.com/jrouwe/JoltPhysics/blob/master/Jolt/Physics/Character/CharacterVirtual.h) [V]).

## Reference Set

Fetched on 2026-12-31 into `animals/horse/` with the maintainer's yes. * A person's face was in it: in the plates the riders' heads are covered by a disc, which keeps their place; of film F1 three stretches without anybody's face are kept, 34 s in all.

| # | Title and address | Shows | Author | Licence | MB |
| --- | --- | --- | --- | --- | --- |
| 1 | [Horse Hansel walking, free (rbm-QP301M8-1887-574)](https://commons.wikimedia.org/wiki/File:Horse_Hansel_walking,_free_%28rbm-QP301M8-1887-574%29.jpg) | A heavy horse walks free, 24 pictures from the side | E. Muybridge, 1887 | Public domain | 3.9 |
| 2 | [Horse Hansel walking, free (rbm-QP301M8-1887-575)](https://commons.wikimedia.org/wiki/File:Horse_Hansel_walking,_free_%28rbm-QP301M8-1887-575%29.jpg) | The same horse, from front and rear | E. Muybridge, 1887 | Public domain | 3.92 |
| 3 | [Horse Eagle trotting, free (rbm-QP301M8-1887-596)](https://commons.wikimedia.org/wiki/File:Horse_Eagle_trotting,_free_%28rbm-QP301M8-1887-596%29.jpg) | A trot without a rider, side and rear | E. Muybridge, 1887 | Public domain | 4.31 |
| 4 | [Horse Hansel cantering, bareback with rider (rbm-QP301M8-1887-615)](https://commons.wikimedia.org/wiki/File:Horse_Hansel_cantering,_bareback_with_rider_%28rbm-QP301M8-1887-615%29.jpg) | Canter, 20 pictures from the side * | E. Muybridge, 1887 | Public domain | 4.05 |
| 5 | [Horse Daisy cantering, saddled with rider (rbm-QP301M8-1887-616)](https://commons.wikimedia.org/wiki/File:Horse_Daisy_cantering,_saddled_with_rider_%28rbm-QP301M8-1887-616%29.jpg) | Canter under a saddle, 24 pictures: the rider's seat, hands and feet * | E. Muybridge, 1887 | Public domain | 4.02 |
| 6 | [Horse Annie G. galloping with rider (rbm-QP301M8-1887-627)](https://commons.wikimedia.org/wiki/File:Horse_Annie_G._galloping_with_rider_%28rbm-QP301M8-1887-627%29.jpg) | Gallop of a racehorse, 20 pictures * | E. Muybridge, 1887 | Public domain | 4.37 |
| 7 | [Marbach Schwarzwälder stehend](https://commons.wikimedia.org/wiki/File:Marbach_Schwarzw%C3%A4lder_stehend.jpg) | Black Forest horse standing, exact side view | Xocolatl, 2012 | CC0 | 0.7 |
| 8 | [Marbach Schwarzwälder Schritt](https://commons.wikimedia.org/wiki/File:Marbach_Schwarzw%C3%A4lder_Schritt.jpg) | The same, walking | Xocolatl, 2012 | CC0 | 0.78 |
| 9 | [Marbach Schwarzwälder Trab](https://commons.wikimedia.org/wiki/File:Marbach_Schwarzw%C3%A4lder_Trab.jpg) | The same, fast, all feet in the air | Xocolatl, 2012 | CC0 | 0.42 |
| 10 | [Marbach Schwarzwälder Trab von vorn](https://commons.wikimedia.org/wiki/File:Marbach_Schwarzw%C3%A4lder_Trab_von_vorn.jpg) | The same from half in front | Xocolatl, 2012 | CC0 | 0.97 |
| 11 | [Marbach Schwarzwälder Galopp](https://commons.wikimedia.org/wiki/File:Marbach_Schwarzw%C3%A4lder_Galopp.jpg) | The same in a gallop, mane and tail flying; people far off are covered | Xocolatl, 2012 | CC0 | 0.6 |
| 12 | [Marbach Schwarzwälder Profil](https://commons.wikimedia.org/wiki/File:Marbach_Schwarzw%C3%A4lder_Profil.jpg) | Head, neck and long mane from near by | Xocolatl, 2010 | Public domain | 1.6 |
| 13 | [Haflinger horse on pasture in the Netherlands](https://commons.wikimedia.org/wiki/File:Haflinger_horse_on_pasture_in_the_Netherlands.jpg) | A horse that grazes, side view | P. Jantunen (Niora), 2006 | Public domain | 1.45 |
| 14 | [Oim My Aching Hooves (4687169255)](https://commons.wikimedia.org/wiki/File:Oim_My_Aching_Hooves_%284687169255%29.jpg) | Two hooves with hair at the fetlocks | A. Levine | CC0 | 0.55 |
| 15 | [Get Ready, Horses! (2672001616)](https://commons.wikimedia.org/wiki/File:Get_Ready,_Horses!_%282672001616%29.jpg) | A saddled horse, side view | cogdogblog | CC0 | 1.03 |

| # | Title and address | Shows | Author | Licence | MB |
| --- | --- | --- | --- | --- | --- |
| F1 | [20120616Domaene Mechtildshausen04](https://commons.wikimedia.org/wiki/File:20120616Domaene_Mechtildshausen04.ogv) | A horse led in a hall: walks, turns, stands. 109 s, 640 × 480 * | AnRo0002, 2012 | CC0 | 81.1 |
| F2 | [2022-07-14 IZLIV SOČE PERISSODACTYLA kamarški konji 2](https://commons.wikimedia.org/wiki/File:2022-07-14_IZLIV_SO%C4%8CE_PERISSODACTYLA_kamar%C5%A1ki_konji_2.webm) | Camargue horses walk and stand close by. 27 s, 1280 × 720 | NaIzletuSi, 2022 | CC BY 3.0 | 36.4 |
| F3 | [Horses running in a pasture](https://commons.wikimedia.org/wiki/File:Horses_running_in_a_pasture.webm) | Several run free, twice close by: trot and gallop. 68 s, 1920 × 1080 | Field of Dreams | CC BY 3.0 | 113.9 |

Photographs 33 MB, films 231 MB. F2 and F3 need a credit where a sheet shows them.

**Data for the trial:** one ridden Icelandic horse, `HorseF-BAS_RIDER.mat` with its timing file (81 MB), is there too. Still missing: EquiMoves (0.29 MB), whose site wants a check by hand, and Quaternius' horse (3.4 MB), whose download was over its daily quota.

**Targets for the tests:** the bone shares of section 1 within 5%; 500 to 600 kg at 1.53 m; the strides and shares on the ground of section 2 within 10%; withers 7, 9 and 18 cm up and down within a third.

## Not found

- A free recording of a horse's gallop, or any with thighs and shanks that may ship.
- The intervals of plates 574, 596, 615 and 616: *Animals in Motion* lists some. Without them speed follows from the grid and the stride.
- How high a saddle and its stirrups sit; how riders get on, in numbers.
- Free pictures of a clothed rider close by without a face.
