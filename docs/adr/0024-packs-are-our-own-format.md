---
status: accepted
---

# Packs are our own format, not zip

A shipped game reads its cooked Assets from Packs. [assets.md](../design/assets.md) planned a file of our own: a zstd table of contents, entries memory-mapped read-only. It left open whether a plain zip would do for v1. M2 slice 8a measured both, with the same 4096 stored entries of 16 KiB each ([research](../research/packs-and-ktx2.md)).

| On the development machine, warm file cache | `.cpack` | zip, BCL `ZipArchive` |
| --- | --- | --- |
| Open and index by name (`Packs.Open*4096`) | 0.62 ms, 0.79 MB allocated | 2.12 ms, 3.46 MB allocated |
| Find and read one entry (`Packs.Read*16K`) | 3.6 µs, 0 B | 4.8 µs, 128 B |
| Bytes beyond the entries | 12.7 KB | 467 KB |

## Decision

Packs use the `.cpack` format, version 1, which `PackWriter` writes and `PackSource` reads:

- **A 64-byte header**, then the entries, each starting on the Pack's alignment (16 bytes by default, a power of two up to 64 KiB).
- **The table of contents** comes last, as one Zstandard frame. It holds 48-byte records in ordinal name order, then the names. Each record has the offset, the stored length, the length, the compression (stored or Zstandard) and 128 bits of the SHA-256 of the content.
- **Open** checks every record and maps the file read-only.
- **Lookups** are a binary search. Reads copy from the mapping and allocate nothing.

The version is in the header. A reader refuses any other version, so a format change bumps it.

## Why not zip

- **Cost per open and per read.** `ZipArchive` builds an object and two strings per entry, and a stream per read. Its entries share one stream, so two Streaming threads can't read one archive at once.
- **No Zstandard.** .NET 11's `ZipArchive` reads stored, Deflate and Deflate64 entries only. A Pack still needs zstd for meshes and other data that KTX2 does not compress itself.
- **No alignment.** A zip entry's data follows a local header of variable length, so its offset is whatever the header leaves. Aligning it needs padding in the extra field, as Android's `zipalign` does, plus a reader that parses local headers.
- **The benefit doesn't survive.** A zip fast enough for streaming needs our own reader over a mapping. That leaves only the tooling, and players never open Packs.

## Consequences

- `Cook` (slice 8b) writes Packs with `PackWriter`. A test compares the writer's output byte for byte with a committed golden Pack.
- A Pack is replaced by writing a new file and renaming it. On Windows, a mapped Pack can't be renamed over, deleted or opened for writing. Linux ends a process that touches a mapped page of a file cut short.
- The nightly `Fuzz` job fuzzes the header and table of contents ([testing-and-ci.md](../design/testing-and-ci.md)).
- Tools that list or unpack a Pack are ours to write. None is planned before a modding story needs one.
