# Dear ImGui with our own renderer and a UI kit that owns all styling

UI uses Dear ImGui (BRUTAL's docking-branch binding) for both the Editor and game UI, which keeps one toolkit to learn.

BRUTAL's ImGui Vulkan backend has three limits for us:

- It needs a `VkRenderPass`, which our dynamic-rendering render graph doesn't have.
- It cannot output UI brighter than SDR white, which HDR needs.
- It allocates outside our allocator.

So the engine writes its own ImGui renderer. On top of ImGui sits a UI kit with Light, Dark and High Contrast Skins, focus handling for gamepads, Glyphs and an on-screen keyboard. Screens never push their own colours, sizes or styles. That is how every screen stays usable with a gamepad and readable without per-screen effort.
