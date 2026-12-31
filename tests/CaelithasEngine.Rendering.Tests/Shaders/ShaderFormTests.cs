using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Shaders;

// The forms of a shader that AMD's compiler for RDNA 1 and 2 is reported to get wrong (docs/research/amd-shader-compiler.md), found in the SPIR-V
// without a GPU: an address taken out of a buffer, a whole struct with addresses in one load, an address cast to another type, and an 8- or 16-bit load.
public sealed class ShaderFormTests : IDisposable
{
    // What the shaders held when the rule came (docs/plans/amd-safe-shaders.md), per entry point: addresses taken out of buffers, whole structs with addresses,
    // casts. It may only get shorter. A new shader has none of them, and one that lost some lowers its row here. One
    // exception: a whole struct that is now read field by field leaves single addresses, which are the lesser fault, until its record holds none.
    private const string Known = """
        canopy canopySplat 1 0 0
        cull cull 3 0 1
        effects placeParticles 2 0 0
        grass bladeFragment 3 0 0
        grass bladePrepassVertex 2 0 0
        grass bladeVertex 1 0 0
        grass cardFragment 4 0 1
        grass cardPrepass 1 0 1
        grass cardPrepassVertex 2 0 0
        grass cardVertex 1 0 0
        grass grassBlades 3 0 0
        grass grassCards 2 0 0
        grass grassPress 3 0 0
        grass grassTiles 1 0 0
        ground-cover groundCoverSplat 2 0 0
        impostor impostorFragment 2 0 0
        impostor impostorPlainFragment 2 0 0
        impostor impostorPlainPrepassVertex 2 0 0
        impostor impostorPrepassVertex 2 0 0
        mesh meshFragment 2 0 0
        mesh meshVertex 2 0 0
        mesh outlineFragment 1 0 0
        mesh outlinePrepassVertex 11 0 0
        mesh outlinePrepassVertexFaded 11 0 0
        mesh outlineVertex 4 0 0
        mesh prepassVertex 7 0 0
        mesh prepassVertexFaded 7 0 0
        mesh prepassVertexMasked 7 0 0
        mesh shadowVertexMasked 2 0 0
        mist mistFragment 2 0 0
        mist mistLight 2 0 0
        sky-objects starVertex 2 0 0
        terrain prepassVertex 11 0 2
        terrain standInPrepassVertex 11 0 2
        terrain standInVertex 4 0 1
        terrain terrainFragment 4 0 1
        terrain terrainVertex 4 0 1
        terrain texturedFragment 9 0 6
        terrain texturedPrepass 1 0 1
        terrain wireVertex 4 0 1
        water waterFragment 13 0 2
        water waterPrepassVertex 17 0 2
        water waterVertex 7 0 1
        """;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void No_shader_takes_more_addresses_out_of_buffers_than_when_the_rule_came()
    {
        var requests = Requests();
        var compiler = new ShaderCompiler(
            [new EmbeddedAssetSource(typeof(Renderer).Assembly)],
            new AssetCache(new AssetCacheOptions { Directory = _folder.GpuCache() }, NullLogger.Instance, TimeProvider.System),
            NullLogger.Instance);
        var found = new SortedDictionary<string, Forms>(StringComparer.Ordinal);
        foreach (var shader in compiler.CompileAll(requests))
        {
            Assert.True(shader.Succeeded, shader.Diagnostics);
            foreach (var entry in shader.Layout.EntryPoints)
            {
                var name = shader.Layout.EntryPoints.Length == 1 ? "main" : entry.Name;
                var forms = FormsOf(MemoryMarshal.Cast<byte, uint>(shader.Spirv.Span).ToArray(), name);
                Assert.True(forms.Narrow == 0, $"{entry.Name} in {shader.Request.Module} loads 8 or 16 bits through an address.");
                if (forms != default)
                {
                    // The Shading Presets link other models into one shader: the larger number of each counts.
                    var key = $"{Path.GetFileNameWithoutExtension(shader.Request.Module.Value)} {entry.Name}";
                    var other = found.GetValueOrDefault(key);
                    found[key] = new Forms(Math.Max(forms.Addresses, other.Addresses), Math.Max(forms.Structs, other.Structs), Math.Max(forms.Casts, other.Casts), 0);
                }
            }
        }

        var now = string.Join('\n', found.Select(f => string.Create(CultureInfo.InvariantCulture, $"{f.Key} {f.Value.Addresses} {f.Value.Structs} {f.Value.Casts}")));
        Assert.True(Known == now, $"The shaders' forms changed. More of any is a fault: take the address from a push constant or a binding. Fewer is good: write the new list here.\n{now}");
    }

    private readonly record struct Forms(int Addresses, int Structs, int Casts, int Narrow);

    // Every request that a pass of the renderer names, and no shader of the engine left out.
    private static List<ShaderRequest> Requests()
    {
        var requests = new List<ShaderRequest>();
        foreach (var field in typeof(Renderer).Assembly.GetTypes().SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
        {
            if (field.FieldType == typeof(ShaderRequest))
            {
                requests.Add((ShaderRequest)field.GetValue(null)!);
            }
            else if (field.FieldType == typeof(ImmutableArray<ShaderRequest>))
            {
                requests.AddRange((ImmutableArray<ShaderRequest>)field.GetValue(null)!);
            }
        }

        // The noise probe asks by what the GPU offers, and takes no address.
        var source = new EmbeddedAssetSource(typeof(Renderer).Assembly);
        var named = requests.Select(request => request.Module).Append(AssetName.Parse("engine/shaders/noise-probe.slang")).ToHashSet();
        foreach (var module in source.List().Where(name => name.Value.EndsWith(".slang", StringComparison.Ordinal) && !named.Contains(name)))
        {
            Assert.True(source.TryRead(module, out var bytes));
            Assert.False(System.Text.Encoding.UTF8.GetString(bytes).Contains("[shader(\"", StringComparison.Ordinal), $"No request names {module}, so its forms go unseen.");
        }

        return requests;
    }

    // SPIR-V 1.6, section 3.52. An address is a pointer in the storage class PhysicalStorageBuffer.
    private static Forms FormsOf(uint[] words, string entryPoint)
    {
        const uint physical = 5349;
        var addresses = new HashSet<uint>();                  // pointer types that are addresses
        var narrow = new HashSet<uint>();                     // 8- and 16-bit scalars
        var structs = new Dictionary<uint, uint[]>();         // members, and an array's element
        var types = new Dictionary<uint, uint>();             // of each value that is an address
        var functions = new Dictionary<uint, List<int>>();    // where each function's instructions start
        var (entry, function) = (0u, 0u);
        for (var at = 5; at < words.Length; at += (int)(words[at] >> 16))
        {
            var (op, length) = (words[at] & 0xFFFF, (int)(words[at] >> 16));
            switch (op)
            {
                case 15 when MemoryMarshal.AsBytes(words.AsSpan(at + 3, length - 3)) is var name && name[..name.IndexOf((byte)0)].SequenceEqual(System.Text.Encoding.UTF8.GetBytes(entryPoint)):
                    entry = words[at + 2];
                    break;
                case 21 or 22 when words[at + 2] < 32:
                    narrow.Add(words[at + 1]);
                    break;
                case 32 when words[at + 2] == physical:
                    addresses.Add(words[at + 1]);
                    break;
                case 39 when words[at + 2] == physical: // OpTypeForwardPointer: its OpTypePointer may come after the struct that holds it
                    addresses.Add(words[at + 1]);
                    break;
                case 30:
                    structs[words[at + 1]] = words[(at + 2)..(at + length)];
                    break;
                case 28 or 29:
                    structs[words[at + 1]] = [words[at + 2]];
                    break;
                case 54:
                    function = words[at + 2];
                    functions[function] = [];
                    break;
                case 56:
                    function = 0;
                    break;
            }

            if (function != 0)
            {
                functions[function].Add(at);
                if (length > 2 && addresses.Contains(words[at + 1]))
                {
                    types[words[at + 2]] = words[at + 1];
                }
            }
        }

        bool Holds(uint type) => structs.TryGetValue(type, out var members) && members.Any(member => addresses.Contains(member) || Holds(member));

        var forms = default(Forms);
        var seen = new HashSet<uint>();
        var open = new Stack<uint>([entry]);
        while (open.TryPop(out var next))
        {
            if (!seen.Add(next))
            {
                continue;
            }

            foreach (var at in functions[next])
            {
                switch (words[at] & 0xFFFF)
                {
                    case 57: // OpFunctionCall
                        open.Push(words[at + 3]);
                        break;
                    case 61 when types.ContainsKey(words[at + 3]): // OpLoad through an address
                        var type = words[at + 1];
                        forms = forms with
                        {
                            Addresses = forms.Addresses + (addresses.Contains(type) ? 1 : 0),
                            Structs = forms.Structs + (Holds(type) ? 1 : 0),
                            Narrow = forms.Narrow + (narrow.Contains(type) ? 1 : 0),
                        };
                        break;
                    case 124 when addresses.Contains(words[at + 1]): // OpBitcast
                        forms = forms with { Casts = forms.Casts + 1 };
                        break;
                }
            }
        }

        return forms;
    }
}
