# Research: a small, fast, behaviour-focused test strategy (for humans and AI agents)

Tags: [V] fetched this session; [M] from memory, unverified.

## 1. What do we test, and at what level?

**Findings**

- Test observable behaviour through the public interface. Google: tests that use public APIs are explicit contracts, a failure means real users would break too, and the ideal test is "unchanging": edited only when requirements change, not on refactor/feature/bugfix. [V] https://abseil.io/resources/swe-book/html/ch12.html
- Kent Beck's Test Desiderata lists 12 properties (isolated, composable, deterministic, fast, writable, readable, behavioral, structure-insensitive, automated, specific, predictive, inspiring). Key point: they trade off, so choose deliberately. Two to protect hardest: *structure-insensitive* (survives refactors) and *behavioral* (fails when behaviour changes). [V] https://testdesiderata.com/
- Fowler: "unit" is ill-defined. Solitary tests replace collaborators with doubles; sociable tests use real ones. Early xUnit practice was sociable; he personally prefers the classic (sociable) style and uses doubles mainly to remove non-determinism (remote services). [V] https://martinfowler.com/bliki/UnitTest.html
- Practical Test Pyramid: push tests as far down as possible, delete higher-level tests that duplicate lower ones, test via the public interface, and treat a felt need to test a private method as a sign the class should be split. [V] https://martinfowler.com/articles/practical-test-pyramid.html
- Google blog posts "Test Behavior, Not Implementation" and "Prefer Testing Public APIs Over Implementation-Detail Classes": only titles and comments came back, which say: assert what callers observe, helpers are exercised through the public API, a complex helper may get its own tests. [V, partial] https://testing.googleblog.com/2013/08/testing-on-toilet-test-behavior-not.html , https://testing.googleblog.com/2015/01/testing-on-toilet-prefer-testing-public.html
- Ian Cooper, "TDD, Where Did It All Go Wrong": the unit of a test is a unit of *behaviour* (a module/feature), not a class; test the public API of the module; a new class is not a reason for a new test; refactoring must not need test edits. [M, video fetch failed] https://www.youtube.com/watch?v=EZ05e7EMOLM
- SWE at Google ch. 11: small tests run in one process, no sleep/IO/blocking calls (doubles for heavy deps); medium = one machine, localhost allowed; large = multi-machine. Rough count split 80/15/5 (small/medium/large), team-dependent. No numeric time limits are given on that page. [V] https://abseil.io/resources/swe-book/html/ch11.html

**Applied to us.** The "service" is a package seam (deep module). A sociable test through its public interface, with fakes only at hardware/OS/time edges, is our honeycomb, and still "small" because it is in-process.

## 2. Mocks, fakes, stubs, interaction testing

**Findings**

- Interaction tests (verify calls on collaborators) are more brittle than state tests: they depend on *how* a result is reached, can pass while a bug exists, and can fail after a harmless refactor. Overuse of mocking frameworks is named as the most common cause of brittle interaction tests. Prefer real objects when fast and deterministic. [V] https://abseil.io/resources/swe-book/html/ch12.html
- SWE at Google ch. 13: prefer real implementation, then fake, stub, mock last; fakes need contract tests against the real thing [M] https://abseil.io/resources/swe-book/html/ch13.html

**Taxonomy.** Stub = canned answer. Fake = lightweight working implementation (loopback Transport, fake clock, headless device). Mock = asserts calls.

## 3. Coverage, mutation testing, risk


- Coverage % measures execution, not assertion; a target invites tests with no assertions (Goodhart's law: "when a measure becomes a target..." [M] Strathern's phrasing of Goodhart's law). Google: coverage finds untested code, it is not a goal [M] https://testing.googleblog.com/2020/08/code-coverage-best-practices.html
- Mutation testing asks "would the suite notice if the code were wrong?" Stryker.NET inserts bugs and checks tests fail. [V] https://stryker-mutator.io/docs/stryker-net/introduction/
- Stryker.NET config [V] https://stryker-mutator.io/docs/stryker-net/configuration/: `since` (git diff against a committish; unchanged code gets no result) for per-PR runs; `mutate` globs to scope; `coverage-analysis` default `perTest`; `break-at` threshold; `test-runner` `vstest` or preview `mtp`.

## 4. High-leverage test types for an engine

- **Property-based:** CsCheck is C#-native, no separate Arb classes, automatic shrinking, seed printed on failure (`CsCheck_Seed` env var replays), `Single`/`Hash` to pin examples/output hashes without data files. [V] https://github.com/AnthonyLloyd/CsCheck/blob/master/README.md. FsCheck is the older F#-first alternative [M] https://fscheck.github.io/FsCheck/. Pick CsCheck. Targets: serializer round-trips, Universe Position conversions, ECS invariants, Generator invariants, net message codecs.
- **Golden/snapshot (Verify):** serializes a result, compares to committed `.verified.*` file, writes `.received.*` on diff; scrubbers; `Verify.XunitV3`. [V] https://github.com/VerifyTests/Verify. Hash-pinned Generator tests are cheapest; use Verify only where a human must read the diff. Rule: snapshots small and human-readable, otherwise they become change detectors.
- **Fuzzing:** SharpFuzz instruments .NET assemblies for AFL/libFuzzer. [M] https://github.com/Metalnem/sharpfuzz. Scheduled job only; promote each crash to a regression test. Targets: Transport message parsers, asset/file importers, Recipe/config parsers.
- **Deterministic simulation:** with fixed seed, fake time and the loopback Transport, run N ticks and assert invariants or compare a state hash. One scenario test often replaces dozens of unit tests (idea popularised by FoundationDB [M] https://www.youtube.com/watch?v=4fFDFbi3toc).
- **Allocation tests and benchmarks:** keep as policy (bytes per hot path; performance in the Bench tool, not unit tests).

## 5. Test bloat and AI agents

**Primary guidance found**

- Anthropic, Claude Code best practices: agents need a check they can run to know they are done ("give it a check to run"); CLAUDE.md should hold what Claude cannot infer (exact test commands); ask for *evidence* (command and output). Bloat warning: a reviewer that is asked to find problems always finds something, and fixing every finding yields "extra abstraction layers and tests for cases that can't happen", so tell reviewers to skip style and focus on correctness. [V] https://code.claude.com/docs/en/best-practices
- That page has no guidance on test *quantity*, and I fetched none from GitHub/OpenAI/Beck. Beck's "augmented coding" posts (he complains the agent deletes tests or cheats to make them pass) [M] https://tidyfirst.substack.com/. The rules below are our design, not vendor-endorsed.

**Rules that fit an agent (proposed, each tied to a source above)**

1. Unit of test = one behaviour of a package's public interface (Cooper, Google ch. 12). A new class or method is never by itself a reason for a new test.
2. Name tests as behaviour sentences ("Frustum culling excludes a box behind the camera"). If you cannot say it as a requirement a user would care about, do not write it.
3. Before adding a test, say which existing test it extends. Prefer a new `[InlineData]`/`MemberData` row or an extra assertion in an existing behaviour test over a new method (Beck: composable, writable).
4. Assert on results/state, not calls. NSubstitute `Received()` is allowed only for an outbound effect that *is* the behaviour and has no observable state (e.g. "a packet was sent to the Transport"). Prefer a fake that records. (Google ch. 12)
5. Fakes at seams only: GPU, window, audio, network, clock, filesystem. Never fake our own internal classes; use the real ones.
6. Forbidden: tests of private/internal members via `InternalsVisibleTo`, trivial getters/setters/records/DTOs/constructors, framework or BCL behaviour, generated code, enum `ToString`, and "does not throw" tests with no outcome.
7. Bug fix = one regression test that failed before the fix, at the highest seam where the bug is observable. Not a test per touched method.
8. Test budget per change: aim for at most about 1 new test method per behaviour changed, theory rows are free. Over 5 new methods in one PR needs a written reason in the PR body.
9. Deletion test: for any test you add or touch, ask "if I delete this and a refactor breaks nothing observable, would the suite still catch a real bug?" If the answer is yes it is redundant: delete it. Delete, do not patch, tests that break only on refactors.
10. Never weaken, skip or delete an existing failing test to get green without stating why the *requirement* changed. Never special-case the test input in production code. (Beck's complaint [M]).
11. Prefer one property or golden test over many examples for data-shaped contracts.
12. Run the fast suite and show the output (Anthropic: ask for evidence).

Put these in AGENTS.md as a short block; link here for rationale.

## 6. Keeping the suite fast

- xUnit parallelization: default mode is `collections`; each class is its own collection, so classes run in parallel and tests within a class do not; default threads = CPU thread count; assemblies run sequentially unless `ParallelizeAssemblies=true`. Shared state forces `[Collection]`. In v3 4.0+ a `Parallelization` assembly attribute replaces `CollectionBehavior`, and `ParallelMode.All` allows every test to run in parallel with finer opt-outs (class/method/theory/data row). [V] https://xunit.net/docs/running-tests-in-parallel
- Google's "small" (no sleep/IO/blocking) matches our analyzer ban on sleeps and clocks. Flaky tests erode trust near 1% rate; reruns only hide causes. [V] ch. 11
- Traits/categories to split suites: xUnit `[Trait("Category","Slow")]` plus filter at the runner (with Microsoft.Testing.Platform use `--filter-trait`/`--filter-not-trait` style query filters; confirm switches) [M] https://xunit.net/docs/query-filter-language.

## Recommendation for us

1. **Shape: honeycomb at package seams.** For each package, most tests are sociable tests through the package's public interface, real internals, fakes only at the hardware/OS/clock edge. Few end-to-end (scripted sample-game runs).
2. **Level budget (by count, guideline):** about 70% in-process behaviour tests (all "small" by the Google definition), about 25% property/golden/simulation, about 5% scripted runs and allocation tests. Everything in the PR suite must be small: no sleeps, IO, GPU, network.
3. **PR suite under 60 s for the whole solution (our goal, not a sourced number);** a test over 1 s needs a `Slow` trait and a nightly slot.
4. **Nightly:** Stryker.NET on a rotating package or with `--since` main for changed files, with a soft target tracked as a trend (not a gate at first); SharpFuzz on parsers; long deterministic simulations; property tests with higher iteration counts.
5. **No coverage % gate.** Use coverage and surviving mutants only to find untested behaviour; give agents no number. Risk-based: spend extra tests (properties, fuzz, simulation) on wire formats, coordinates, determinism and hot paths; leave glue code to the scripted runs.
6. **NSubstitute policy:** allowed for stubs and for one-off outbound-effect checks at a seam. A second `Received()` in the same test is a smell; a fake usually is better. Every in-repo fake (headless GPU/window/audio, loopback Transport, fake clock) gets a *contract test suite* run against both the fake and the real adapter where one exists (Google ch. 13 [M]).
7. **Adopt:** CsCheck for properties; keep hash pins for Generators and use Verify only for human-readable snapshots; keep `Eventually.Until` and fake time.
8. **Enforce with tooling where an analyzer can**: ban `InternalsVisibleTo` to test projects except for named exceptions; ban `Received(` outside a `Seams` helper namespace; fail on tests with no assertion; one trait-based `Category` filter in CI. Put the agent rules in section 5 (1-10) into AGENTS.md.

## Gotchas

- Public-API testing can make failures less localizable (critique in the Google post comments [V]); fix with small seams and good assertion messages, not internal tests.
- Golden tests rot into change detectors if large or noisy; keep them small and scrub volatile values.
- Mutation testing is slow; keep it off the PR path. Survivors in logging/`ToString`/guards are noise; do not chase 100%.
- Fakes drift from the real thing: without a shared contract test, "tests pass, device fails". The scripted sample-game run is the backstop.
- Agents told to "reduce tests" may delete valuable ones; told "must pass" may weaken them. Require "state where the requirement is still covered" and review test diffs by hand.
- xUnit v3 is on Microsoft.Testing.Platform: verify that Stryker.NET's `mtp` runner (preview) works with our setup, or use vstest mode, before planning the nightly job. [V: option exists, preview]
- [M] items (Cooper talk, FoundationDB, SharpFuzz, ch. 13, coverage post, Beck, trait switches) need re-fetching before public quotes.
