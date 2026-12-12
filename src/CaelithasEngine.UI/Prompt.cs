using System.Text;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI;

// A prompt formatted for one family: its text with each {Action} marker swapped for that Action's Glyphs. Built on a
// cache miss, then drawn every Frame without allocating. It stays current while the Bindings it read are unchanged.
internal sealed class Prompt
{
    private readonly Part[] _parts;
    private readonly DeviceFamily _devices;

    private Prompt(Part[] parts, DeviceFamily devices)
    {
        _parts = parts;
        _devices = devices;
    }

    public ReadOnlySpan<Part> Parts => _parts;

    // Parses text: "{Name}" or "{Map/Name}" is an Action's Glyphs, "{Confirm}" and "{Back}" the kit's own buttons,
    // "{{" and "}}" are braces. A marker naming no Action, or a lone brace, stays as written, so a typo shows instead
    // of vanishing.
    public static Prompt Build(string text, GlyphFamily family, bool swap, PlayerInput input, IPlatform platform)
    {
        var devices = family == GlyphFamily.KeyboardMouse ? DeviceFamily.KeyboardMouse : DeviceFamily.Gamepad;
        var parts = new List<Part>();
        var literal = new StringBuilder();
        var span = text.AsSpan();
        var i = 0;
        while (i < span.Length)
        {
            var c = span[i];
            if ((c == '{' || c == '}') && i + 1 < span.Length && span[i + 1] == c)
            {
                literal.Append(c);
                i += 2;
                continue;
            }

            // A name runs to the next '}'; another '{' first means this one was stray and stays as text.
            var close = c == '{' ? span[(i + 1)..].IndexOfAny('{', '}') : -1;
            if (close < 0 || span[i + 1 + close] == '{')
            {
                literal.Append(c);
                i++;
                continue;
            }

            var name = span.Slice(i + 1, close);
            var marker = Marker(name, family, swap, devices, input, platform);
            if (marker is { } part)
            {
                Flush(parts, literal);
                parts.Add(part);
            }
            else
            {
                literal.Append(span.Slice(i, close + 2));
            }

            i += close + 2;
        }

        Flush(parts, literal);
        return new Prompt([.. parts], devices);
    }

    // Whether every Action's Binding is still the one this prompt shows.
    public bool IsCurrent(PlayerInput input)
    {
        foreach (ref readonly var part in _parts.AsSpan())
        {
            if (part.Action is { } action && FirstBinding(input, action, _devices) != part.Binding)
            {
                return false;
            }
        }

        return true;
    }

    // The text with each Glyph as "[Name]", for tests and logs.
    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (var part in _parts)
        {
            if (part.Glyphs is null)
            {
                text.Append(part.Text);
                continue;
            }

            foreach (var glyph in part.Glyphs)
            {
                text.Append('[').Append(glyph.Name).Append(']');
            }
        }

        return text.ToString();
    }

    private static Part? Marker(ReadOnlySpan<char> name, GlyphFamily family, bool swap, DeviceFamily devices, PlayerInput input, IPlatform platform)
    {
        var keys = devices == DeviceFamily.KeyboardMouse;
        if (name.SequenceEqual("Confirm"))
        {
            return Fixed(keys ? Key.Enter : Glyphs.Confirm(swap), family, platform);
        }

        if (name.SequenceEqual("Back"))
        {
            return Fixed(keys ? Key.Escape : Glyphs.Back(swap), family, platform);
        }

        if (name.IsEmpty || input.FindAction(name) is not { } action)
        {
            return null;
        }

        var binding = FirstBinding(input, action, devices);
        if (binding.IsEmpty)
        {
            return new Part("", [Glyph.Unbound], action, binding);
        }

        var glyphs = new Glyph[binding.Parts];
        for (var p = 0; p < glyphs.Length; p++)
        {
            glyphs[p] = Glyphs.For(binding.Part(p), family, platform);
        }

        return new Part("", glyphs, action, binding);
    }

    private static Part Fixed(DeviceInput input, GlyphFamily family, IPlatform platform) =>
        new("", [Glyphs.For(input, family, platform)], null, default);

    // The first bound slot of the family; a prompt shows one way to press an Action.
    private static Binding FirstBinding(PlayerInput input, InputAction action, DeviceFamily devices)
    {
        for (var slot = 0; slot < PlayerInput.SlotsPerFamily; slot++)
        {
            var binding = input.BindingAt(new BindingSlot(action, devices, slot));
            if (!binding.IsEmpty)
            {
                return binding;
            }
        }

        return Binding.None;
    }

    private static void Flush(List<Part> parts, StringBuilder literal)
    {
        if (literal.Length > 0)
        {
            parts.Add(new Part(literal.ToString(), null, null, default));
            literal.Clear();
        }
    }

    // Text, or the Glyphs of a marker: an Action's, read from Binding, or the kit's Confirm or Back.
    internal readonly record struct Part(string Text, Glyph[]? Glyphs, InputAction? Action, Binding Binding);
}

// The prompts formatted so far, per text, family and swap setting. Text is the translated string, so each language
// has entries of its own. A layout change clears it; a rebind rebuilds the prompts that read the old Binding.
internal sealed class PromptCache(PlayerInput input, IPlatform platform)
{
    // Far more than a game's prompts: past it, text built per Frame would grow the cache without end. Ui.Prompt's
    // docs state it.
    private const int Limit = 1024;

    private readonly Dictionary<Key, Prompt> _prompts = [];
    private int _labels;

    public Prompt Get(string text, GlyphFamily family, bool swap, int labels)
    {
        if (labels != _labels || _prompts.Count >= Limit)
        {
            _prompts.Clear();
            _labels = labels;
        }

        var key = new Key(text, family, swap);
        if (_prompts.TryGetValue(key, out var prompt) && prompt.IsCurrent(input))
        {
            return prompt;
        }

        prompt = Prompt.Build(text, family, swap, input, platform);
        _prompts[key] = prompt;
        return prompt;
    }

    private readonly record struct Key(string Text, GlyphFamily Family, bool Swap);
}
