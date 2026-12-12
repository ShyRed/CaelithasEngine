# Dear ImGui with our own renderer and a UI kit that owns all styling

UI uses Dear ImGui (BRUTAL's docking-branch binding) for both the Editor and game UI, which keeps one toolkit to learn.

BRUTAL's ImGui Vulkan backend has three limits for us:

- It needs a `VkRenderPass`, which our dynamic-rendering render graph doesn't have.
- It cannot output UI brighter than SDR white, which HDR needs.
- It allocates outside our allocator.

So the engine writes its own ImGui renderer. On top of ImGui sits a UI kit with Light, Dark and High Contrast Skins, focus handling for gamepads, Glyphs and an on-screen keyboard. Screens never push their own colours, sizes or styles. That is how every screen stays usable with a gamepad and readable without per-screen effort.

Built in M1 slice 8 ([imgui-renderer.md](../design/imgui-renderer.md)). The binding is Dear ImGui 1.92, whose texture protocol lets fonts grow at run time; Dear ImGui's own Vulkan backend uploads those textures by waiting for the queue to go idle, one more reason for our own renderer.
