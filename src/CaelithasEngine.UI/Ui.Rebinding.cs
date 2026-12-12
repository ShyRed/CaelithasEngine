using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// Rebinding rows: an Action's name and the Glyphs of one Binding slot, and the capture that listens for its next input.
// The capture is a modal popup with nothing to focus, so the heard input, Escape and Start never reach the Screen.
public sealed unsafe partial class Ui
{
    private readonly Dictionary<RowGlyphsKey, RowGlyphs> _rowGlyphs = [];
    private BindingSlot? _capture;
    private bool _captureOpening;
    private ImGuiID _captureReturn;
    private Glyph _startGlyph;
    private GlyphFamily _startGlyphFamily = GlyphFamily.KeyboardMouse;

    /// <summary>A row for one Binding slot: <paramref name="label"/>, then the Glyphs of the slot's Binding. Activating it listens for the next input of the slot's family and binds it.</summary>
    /// <remarks>
    /// <para>
    /// A dialog names the family while it listens. Escape or Start cancel, and nothing is heard for 10 s cancels too
    /// (<see cref="PlayerInput.Listen"/>); the input that opened it is ignored until released. An input that another
    /// Action of the same Action Map uses swaps the two: that slot gets this slot's old Binding, so nothing is left
    /// unbound. Keys and the mouse bind keyboard and mouse slots, pad buttons and triggers pad slots, and the Glyphs
    /// follow the keyboard layout and the pad family as prompts do. Menu input (Confirm, Back, arrows) is the kit's own
    /// and never rebinds.
    /// </para>
    /// <para>
    /// Save after a change: <c>game.Settings.Section(ActionsJson.Default.ActionSettings).Value = input.ToSettings()</c>,
    /// then <c>game.Settings.Save()</c>. <c>UseClient()</c> applies them at the next start.
    /// </para>
    /// </remarks>
    /// <param name="label">The Action's name as the player reads it.</param>
    /// <param name="slot">The Action, device family and slot this row rebinds. Button Actions only.</param>
    /// <returns>True in the Frame the Binding changed, also when a swap changed another slot.</returns>
    /// <exception cref="ArgumentException"><paramref name="slot"/> is not of a Button Action.</exception>
    /// <example>
    /// <code>
    /// if (ui.Rebinding("Interact", new BindingSlot(Explore.Interact, DeviceFamily.Gamepad, 0)))
    ///     SaveBindings();
    /// </code>
    /// </example>
    [HotPath]
    public bool Rebinding(ReadOnlySpan<char> label, BindingSlot slot)
    {
        UseWhileDrawing();
        if (slot.Action is not ButtonAction)
        {
            throw new ArgumentException($"Rebinding rows take Button Actions; '{slot.Action}' is not one.", nameof(slot));
        }

        var pressed = Row(label, VisibleText(label), ControlKind.Rebinding, selected: false, out var min, out var max);
        DrawRowGlyphs(slot, min, max);
        if (pressed && _capture is null)
        {
            _host.Actions.Listen(slot.Family);
            _capture = slot;
            _captureOpening = true;
            _captureReturn = _focus;
        }

        return _capture == slot && Capture(VisibleText(label), slot);
    }

    // The Glyphs of the slot's Binding, from the row's middle, like a slider's track.
    [HotPath]
    private void DrawRowGlyphs(BindingSlot slot, float2 min, float2 max)
    {
        var family = slot.Family == DeviceFamily.KeyboardMouse ? GlyphFamily.KeyboardMouse
            : GlyphFamily != GlyphFamily.KeyboardMouse ? GlyphFamily
            : Glyphs.Family(ActiveDevice.Gamepad, _host.Input.LastPadType, _padGlyphs);
        var glyphs = RowGlyphsFor(slot, family);
        var height = _bodySize * GlyphHeight;
        var drawList = ImGui.GetWindowDrawList();
        var x = min.X + ((max.X - min.X) * 0.55f);
        var top = ((min.Y + max.Y) / 2f) - (height / 2f);
        for (var i = 0; i < glyphs.Length; i++)
        {
            x += DrawGlyph(drawList, glyphs[i], new float2(x, top), height) + (height * 0.1f);
        }
    }

    // Cached per slot and family; built again when the Binding or the keyboard layout changed.
    [HotPath]
    private Glyph[] RowGlyphsFor(BindingSlot slot, GlyphFamily family)
    {
        var input = _host.Actions;
        var binding = input.BindingAt(slot);
        var labels = _host.Input.KeyLabelsVersion;
        var key = new RowGlyphsKey(slot, family);
        if (_rowGlyphs.TryGetValue(key, out var cached) && cached.Binding == binding && cached.Labels == labels)
        {
            return cached.Glyphs;
        }

        return BuildRowGlyphs(key, binding, labels);
    }

    // A cache miss: after a rebind, a layout change or the first Frame of a row in a family.
    private Glyph[] BuildRowGlyphs(RowGlyphsKey key, Binding binding, int labels)
    {
        var glyphs = binding.IsEmpty ? [Glyph.Unbound] : new Glyph[binding.Parts];
        for (var p = 0; p < binding.Parts; p++)
        {
            glyphs[p] = Glyphs.For(binding.Part(p), key.Family, _host.Input.Platform);
        }

        _rowGlyphs[key] = new RowGlyphs(binding, labels, glyphs);
        return glyphs;
    }

    // The capture dialog for the row that listens: it names the family and how to cancel, and binds what was heard.
    [HotPath]
    private bool Capture(ReadOnlySpan<char> action, BindingSlot slot)
    {
        var opening = _captureOpening;
        _captureOpening = false;
        if (opening)
        {
            ImGui.OpenPopup("##capture"u8, ImGuiPopupFlags.None);
        }

        var input = _host.Actions;
        var changed = false;
        var done = input.ListenState != ListenState.Listening;
        if (input.ListenState == ListenState.Heard)
        {
            changed = Bind(slot, input.Heard);
        }

        var viewport = ImGui.GetMainViewport();
        var centre = viewport.Pos + (viewport.Size / 2f);
        var pivot = (float2?)new float2(0.5f, 0.5f);
        var size = new float2(_columnWidth, 0f);
        ImGui.SetNextWindowPos(in centre, ImGuiCond.Always, in pivot);
        ImGui.SetNextWindowSize(in size, ImGuiCond.Always);
        if (ImGui.BeginPopupModal("##capture"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoNav))
        {
            ImGui.PushFont(_font, _titleSize);
            ImGui.Text(action);
            ImGui.PopFont();
            ImGui.PushTextWrapPos(0f);
            if (slot.Family == DeviceFamily.KeyboardMouse)
            {
                ImGui.Text("Press a key or mouse button. Escape cancels."u8);
            }
            else
            {
                ImGui.Text("Press a pad button or trigger. To cancel, press"u8);
                var height = _bodySize * GlyphHeight;
                DrawGlyph(ImGui.GetWindowDrawList(), StartGlyph(), ImGui.GetCursorScreenPos(), height);
                var space = new float2(height, height);
                ImGui.Dummy(in space);
            }

            ImGui.PopTextWrapPos();
            if (done)
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        if (done)
        {
            input.StopListening();
            _capture = null;
            _wantFocus = _captureReturn;
        }

        return changed;
    }

    // Binds the heard input, swapping with the slot in the same Action Map that used it. A swap the other Action can't
    // take (a key into a composite axis) is undone, and the slot keeps its Binding.
    private bool Bind(BindingSlot slot, DeviceInput heard)
    {
        var input = _host.Actions;
        var old = input.BindingAt(slot);
        Binding binding = heard;
        if (binding == old)
        {
            return false;
        }

        var conflict = input.FindConflict(slot, binding);
        try
        {
            input.Rebind(slot, binding);
            if (conflict is { } other)
            {
                input.Rebind(other, old);
            }
        }
        catch (ArgumentException)
        {
            input.Rebind(slot, old);
            return false;
        }

        return true;
    }

    // The Start button in the family of the pad used last, which cancels a pad capture.
    private Glyph StartGlyph()
    {
        var family = Glyphs.Family(ActiveDevice.Gamepad, _host.Input.LastPadType, _padGlyphs);
        if (family != _startGlyphFamily)
        {
            _startGlyph = Glyphs.For(PadButton.Start, family, _host.Input.Platform);
            _startGlyphFamily = family;
        }

        return _startGlyph;
    }

    private readonly record struct RowGlyphsKey(BindingSlot Slot, GlyphFamily Family);

    private sealed record RowGlyphs(Binding Binding, int Labels, Glyph[] Glyphs);
}
