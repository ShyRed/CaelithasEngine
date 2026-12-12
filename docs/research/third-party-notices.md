# Research: laying out third-party licence notices in a shipped game

Date: 2026-12-12. Tags: [V] = fetched and checked this session against a primary source; [M] = our judgement or from memory, re-verify. Not legal advice.

## 1. Unreal Engine

**Findings**

- Publishing EULA section 10: licence and attribution terms for Third Party Software sit in `/Engine/Source/ThirdParty/Licenses` of each engine install. By using it you accept those terms. [V] https://cdn2.unrealengine.com/Unreal+Engine/faq/UnrealEngineEULA_for_Publishing_v15-b9955ec2954f0e09fade11b2d9acecfc65cb6ab1.pdf
- Section 12: retain and reproduce, in all copies, the notices of Epic "and third parties". It also prescribes two credit lines ("[Product name] uses the Unreal Engine..." and the copyright line) for any Product that has credits. [V] same PDF.
- `.tps` files in that tree describe each component and where its licence lives; Epic ships no merged file. A community tool merges them. [V as search summary only] https://forums.unrealengine.com/t/where-is-the-documentation-for-tps-files/728602

**Recommendation**

- [M] Per-component records plus a build-time merge. Credit lines are fixed text, so the credits screen needs a header block apart from the component list.

## 2. Godot

**Findings**

- `Engine.get_license_text()` returns the engine licence. `get_license_info()` returns a Dictionary of licence name to text. `get_copyright_info()` returns per-component `name` plus `parts` with `files`, `copyright`, `license`. [V] https://github.com/godotengine/godot/blob/master/doc/classes/Engine.xml
- `COPYRIGHT.txt` is machine-readable Debian copyright-format 1.0 (`Files:`, `Copyright:`, `License:` stanzas, licence texts at the end). Third-party entries record only the "main" licence per library. [V] https://github.com/godotengine/godot/blob/master/COPYRIGHT.txt
- "Complying with licenses": for MIT the only requirement is to include the licence text somewhere. Accepted places: credits screen, a licenses screen, output log, an accompanying file, a printed manual, or a link. Pick one. [V] https://raw.githubusercontent.com/godotengine/godot-docs/master/about/complying_with_licenses.rst
- For third-party code it suggests shipping `COPYRIGHT.txt`, renamed `GODOT_COPYRIGHT.txt`. It also says to list notices for textures, sounds, music and fonts, free ones too. [V] same page.

**Recommendation**

- [M] Copy the model: notice data lives in the engine, queryable at runtime, so a credits screen never goes stale.

## 3. Unity

**Findings**

- Packages carry `Third Party Notices.md` and `LICENSE.md` in the package root. Both are optional for private packages and strongly recommended for shared ones. [V] https://docs.unity3d.com/6000.0/Documentation/Manual/cus-legal.html
- Each entry gives Component Name, License Type, Version and a URL to the licence text. `licensesUrl` in `package.json` may point to a hosted page instead. [V as search summary of the page above]
- Unity's docs list entries (name, licence, version, link) and do not require the full text inline. [V]

**Recommendation**

- [M] The entry fields name, SPDX id, version, URL are a good minimum. We should embed full text because a game must work offline.

## 4. Chromium about:credits

**Findings**

- Each shipped dependency has a `README.chromium`. Mandatory fields: `Name`, `URL`, `License`, `License File`, `Shipped`. [V] https://chromium.googlesource.com/chromium/src/+/main/tools/licenses/licenses.py
- `licenses.py scan` fails on missing mandatory fields, and on "License file not found" for any Shipped dependency. `licenses.py credits` renders about:credits from templates. [V] same file; https://chromium.googlesource.com/chromium/src/+/main/docs/adding_to_third_party.md
- `Shipped: no` keeps build-only and test-only code out of about:credits, but it still needs a licence file. [V] adding_to_third_party.md
- `License` is a comma-separated list of SPDX ids checked against an allowlist in depot_tools. Classes: Permissive and Notice (allowed), Reciprocal (allowed for open source), Restricted (approval). [V] adding_to_third_party.md, https://source.chromium.org/chromium/chromium/tools/depot_tools/+/main:metadata/fields/custom/license_allowlist.py

**Recommendation**

- [M] Copy the gate: one metadata record per shipped component, a scan that fails the build on a missing field, missing licence text or an id off the allowlist, and a `Shipped` flag.

## 5. .NET

**Findings**

- dotnet/runtime has `LICENSE.TXT` (MIT) and a ~98 KB `THIRD-PARTY-NOTICES.TXT`, one `License notice for X` section per component, "provided for information only". [V] https://github.com/dotnet/runtime/blob/main/LICENSE.TXT, https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT
- dotnet/extensions has the same pair (its own LICENSE and THIRD-PARTY-NOTICES.TXT). [V] https://github.com/dotnet/extensions
- A self-contained or NativeAOT app copies runtime code into the output, which is a "copy or substantial portion" under MIT. [M] So the MIT text and copyright line must ship, plus the runtime's third-party notices for what is linked.
- The `Microsoft.Extensions.*` packages carry `THIRD-PARTY-NOTICES.TXT` but no `LICENSE` file; their licence is only the nuspec's expression. The runtime packs never reach the build's copy-local items, so their files are not copied. The engine vendors dotnet's `LICENSE.TXT` instead. [V, by listing the package folders]

**Recommendation**

- [M] Treat the .NET runtime as a component with its own entry, and copy its two files into the notice set when publishing self-contained or AOT.

## 6. Licence conditions that decide what ships

- **MIT:** "The above copyright notice and this permission notice shall be included in all copies or substantial portions." So binaries need both. [V] https://github.com/dotnet/runtime/blob/main/LICENSE.TXT
- **Apache-2.0 4(a)-(d):** give recipients a copy of the licence. If the Work has a `NOTICE` file, a derivative must carry its attribution notices in a NOTICE file, in documentation, or "within a display generated by the Derivative Works". So a credits screen satisfies 4(d). [V] https://www.apache.org/licenses/LICENSE-2.0.txt
- **zlib:** no notice is required in binaries. An acknowledgment "would be appreciated but is not required". Source copies keep the notice. [V] https://github.com/madler/zlib/blob/master/zlib.h
- **OFL 1.1:** every bundled copy carries the copyright and licence text, as a file, header or metadata. The font is not sold alone. See `docs/research/ui-fonts.md` section 2. [V]

## 7. Upstream dependencies

Checked with the GitHub API on 2026-12-12. [V]

| Repo | SPDX | LICENSE file | Copyright line (exact) | NOTICE file |
| --- | --- | --- | --- | --- |
| genaray/Arch | Apache-2.0 | `LICENSE.MD` | `Copyright 2022 Lars Matthäus/genaray` | none |
| genaray/Arch.Extended (holds `Arch.LowLevel/`; no separate repo) | Apache-2.0 | `LICENSE.MD` | `Copyright [2022] [genaray / Lars Matthäus]` | none |
| genaray/ZeroAllocJobScheduler | Apache-2.0 | `LICENSE.MD` | `Copyright [2022] [genaray/Lars Matthäus]` | none |
| jtmueller/Collections.Pooled | MIT | `LICENSE.txt` | `Copyright (c) Joel Mueller` | none |
| CommunityToolkit/dotnet | GitHub says NOASSERTION; text is MIT | `License.md` | `Copyright © .NET Foundation and Contributors` | `ThirdPartyNotices.txt` (not a NOTICE) |
| dotnet/runtime | MIT | `LICENSE.TXT` | `Copyright (c) .NET Foundation and Contributors` | `THIRD-PARTY-NOTICES.TXT` |
| dotnet/extensions | MIT | `LICENSE` | `Copyright (c) .NET Foundation. All rights reserved.` | `THIRD-PARTY-NOTICES.TXT` |

- The three genaray lines come from the unfilled Apache appendix boilerplate at the end of each file, not from a header. They differ in spelling between repos. Use each repo's own line.
- No genaray repo has a `NOTICE` file (searched the whole tree), so Apache 4(d) adds nothing beyond the licence text. [V]
- CommunityToolkit `ThirdPartyNotices.txt` lists components it embeds in other projects (for example MVVM Light inspiration). Whether it covers `CommunityToolkit.HighPerformance` was not checked. [M]
- Sources: https://api.github.com/repos/genaray/Arch/license and the repos' `contents` endpoints.

## Recommendation for the engine

What the engine did is in [ADR 0022](../adr/0022-notices-ship-as-files-beside-the-game.md): each package's files are copied verbatim, not merged, so a test can compare them byte for byte. The rest of this section is the recommendation as written before that decision.

Files in a published game: [M]

```
NOTICE.txt                    short: engine name, credit lines, pointer to licenses/
licenses/THIRD-PARTY.txt      merged: one section per component
licenses/texts/<SPDX>.txt     each licence text once
```

- One merged file, generated, not hand-written. Per component: name, version, SPDX id, URL, copyright line(s), then the licence id. Texts appear once and are referenced, which keeps the file small. Include the .NET runtime entry.
- Source of truth: one metadata record per shipped component (name, url, version, spdx, copyright, licenseFile, shipped), including Assets (`assets/provenance.json`). The credits screen reads the same data, embedded in the engine DLL.
- Credits screen: first the fixed credit lines, then components sorted by name. Each is a heading (name, version, licence id) with copyright below. Licence text sits one level down, collapsed or on a "Licenses" sub-screen, so the list stays readable.
- Gate, modelled on Chromium: a test that walks every shipped package and Asset and fails on (a) no record, (b) a missing field, (c) a missing licence text, (d) an SPDX id outside the allowlist. `shipped: false` keeps build-only items out of the output but they still need a licence. Copyright lines come from the upstream LICENSE files, as in section 7.
