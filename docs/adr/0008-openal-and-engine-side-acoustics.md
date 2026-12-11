# OpenAL Soft by default, with Room Acoustics computed in engine C#

Audio plays through an `AudioBackend` seam. The default adapter is OpenAL Soft. It is LGPL and loaded as a separate shared library, so MIT games can use it. They must still ship the LGPL text, point to the library's source, and keep the library replaceable; the engine's notice pipeline handles all three. Occlusion, reverb choice, Playback ranking, buses and snapshots are engine C#, tested without a device. The backend only plays what it is told.

We rejected FMOD as the default because its licence is proprietary and not redistributable with an MIT engine. A game may still add an FMOD adapter. Steam Audio (Apache-2.0) is a candidate for an optional high-fidelity Room Acoustics adapter later. The engine-side ray-based acoustics come first because they work on every backend and they are cheap enough to run on the main thread with a trace budget.
