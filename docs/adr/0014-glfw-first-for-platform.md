---
status: superseded
---

# GLFW first for windows and input, with SDL3 evaluated as the second adapter

Superseded by [ADR 0020](0020-sdl3-for-platform.md): the SDL3 spike succeeded.

`CaelithasEngine.Platform` starts on GLFW. BRUTAL ships both a GLFW binding and the matching ImGui platform backend, and multiple windows work.

SDL3 is better at gamepads: controller type detection for Glyphs, rumble, gyro and a maintained mapping database. It also handles HDR display properties and microphones. But BRUTAL has no ImGui SDL backend, so we would write one. The Platform seam gets an SDL3 adapter in a spike during the Platform milestone. If that spike succeeds, SDL3 becomes the default and this ADR is superseded.
