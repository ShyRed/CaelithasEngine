# Generators are pure, deterministic functions of their Recipe

Refined by [ADR 0029](0029-exact-determinism-covers-gameplay-output.md): exact determinism, the restricted arithmetic and golden hashes cover Gameplay Output. Visual Output stays a pure function of its Recipe on one machine and build, carries a Look Revision, and is tested by invariants and perceptual drift.

A Generator's output depends only on its Recipe (Seed plus parameters) and its version. It holds no state between calls, reads no clocks, and uses no shared random source. Child seeds are derived with keyed hashes. Code that affects gameplay uses a restricted arithmetic: `+ - * /`, comparisons, `floor`/`ceil`/`abs`/`min`/`max`/`clamp` and `sqrt`, plus engine-provided exact functions instead of `Math.Sin/Exp/Pow`. Transcendental functions and fused multiply-add differ across CPUs, operating systems and runtimes.

This lets us cache by Recipe hash, generate on any thread in any order, regenerate instead of saving, and send a Recipe over the network instead of its result.

## Consequences

- Every Generator has golden tests that pin its output hashes for fixed Recipes. Any change in output bumps its version in the same change. Amended by ADR 0029: this holds for Gameplay Output; a Visual Output change bumps the Generator's `LookRevision` instead.
- Visual-only generation (for example, detail noise in shaders, or CPU code marked `[VisualOutput]`) may use normal maths. It must never feed gameplay. Where CPU and GPU must agree, a parity probe checks them at run time.
