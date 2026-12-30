---
status: accepted
---

# Human Generators ship no adult content but never block it; one fixed age rule

Research: [human-variation-and-content.md](../research/human-variation-and-content.md) (section 5). The maintainer accepted it on 2026-12-30. The content notice is in [humans.md](../design/humans.md#content-notice).

The engine takes no position on nudity, body shape, gore or age ratings. A content notice in the human design doc says that legal compliance and ratings are each game's responsibility.

The repository and the engine packages ship no adult-class content. MakeHuman's genital, bulge and pregnancy targets are left out at import. Games add such content themselves through the same target-set mechanism that serves elf ears or beards, so nothing about it is special or blocked: a target set is authored on the CC0 base mesh, imported from glTF morph targets or proxy meshes, and declares a content class in its data.

One rule is fixed: adult-class content is bound to a character only when its Recipe's Age slider is at or above the adult threshold. The check follows the declared content class, not a target-set id. It runs when a target set is bound to a Recipe and again in the bake; a violation throws a stock exception and is never skipped silently. The **Authority** rejects such a Recipe before Replication, and the live GPU expression path plays only targets the bake admitted. Other body sliders, breast size and firmness included, keep their full range at every age.

The reason: sexualised depictions of minors are illegal in many jurisdictions whether drawn or generated (for example 18 U.S.C. § 1466A), and a Generator sampling Seeds could combine adult content with a child body without anyone choosing to. The rule guards against that accident. It depends on target sets declaring their class honestly, it covers only what the human Generator produces, and an MIT fork can remove it. Imported meshes carry no content checks, so medical and educational software brings its own validated models.

## Considered options

- Shipping adult-class target sets in this repository or the main packages: NuGet.org's terms bar obscene content and allow removal at Microsoft's discretion, and GitHub may put such content behind an opt-in notice. Not worth the risk to the whole engine when games can add it.
- A separate opt-in package from this project: same risk to the project's accounts, and MakeHuman offers male targets only, so female anatomy would need new content.
- Age meaning the Age slider plus bounds on head age and proportions: harder to get around, but blocks legitimate adult designs such as very short adult peoples.
- Age-dependent ranges for breast sliders below the threshold: decided against, to keep every slider fully usable; the accident this ADR guards against needs adult-class content.
- No rule, or a rule a game can switch off: the engine could produce the content by sampling, or the risk moves into engine defaults.

## Consequences

- Regression tests pin the rule at the bind and bake seams, on Recipes after upgrade ([ADR 0028](0028-persisted-recipes-carry-a-format.md)) and after population sampling.
- The target-set import tool and its docs are tested and shown with neutral target sets (elf ears), so the path games use for adult content needs no adult content in the repository.
- The import step for MakeHuman data lists the excluded targets, and a spike confirms the CC0 base mesh is neutral without them.
