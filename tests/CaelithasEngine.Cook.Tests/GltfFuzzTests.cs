using System.Text;
using System.Text.RegularExpressions;
using CaelithasEngine.Cook.Gltf;
using CaelithasEngine.Core.Assets;
using CsCheck;

namespace CaelithasEngine.Cook.Tests;

// The in-process half of the nightly Fuzz job's glb, gltf and gltf-accessors targets: random damage to their seeds
// (Assets/gltf-seeds), and in a .gltf random numbers swapped for edge values, which reach the offset, length, stride
// and count checks that byte damage mostly stops short of at the JSON parser. The importer refuses a damaged model with InvalidDataException and nothing else escapes it. The
// limits are the harness's, so a damaged count cannot make a run allocate gigabytes. A crash AFL++ finds becomes a row
// of GltfImportTests.Import_DamagedOrUnsupportedModel_IsRefusedWithAReason.
[Trait("Category", "Fuzz")]
public sealed partial class GltfFuzzTests
{
    private const long MaxDecodedBytes = 16 << 20;
    private const int MaxElements = 1 << 16;

    // Up to eight byte changes and maybe a cut, anywhere in the file.
    private static readonly Gen<((int Position, byte Value)[] Changes, int Cut)> Damage = Gen.Select(
        Gen.Select(Gen.Int.NonNegative, Gen.Byte).Array[1, 8],
        Gen.Int[0, 3].SelectMany(cut => cut == 0 ? Gen.Int[1, 400] : Gen.Const(0)));

    private static readonly string[] EdgeValues =
        ["0", "-1", "1", "3", "4", "5", "255", "256", "65535", "2147483647", "4294967295", "9007199254740993", "1e30", "-1e30", "0.5", "5120", "5126", "34962"];

    // Up to four numbers of a .gltf, each swapped for an edge value.
    private static readonly Gen<(int Number, int Value)[]> NumberDamage = Gen.Select(Gen.Int.NonNegative, Gen.Int[0, EdgeValues.Length - 1]).Array[1, 4];

    [Theory]
    [InlineData("glb/triangle.glb", null)]
    [InlineData("glb/meshopt-ext.glb", null)]
    [InlineData("glb/meshopt-khr.glb", null)]
    [InlineData("gltf/features.gltf", null)]
    [InlineData("gltf/sparse.gltf", null)]
    [InlineData("gltf-accessors.gltf", "gltf-accessors/accessors.bin")]
    public void Import_RandomDamage_CooksOrRefusesWithInvalidDataOnly(string model, string? buffer)
    {
        var content = Seed(model);
        var bin = buffer is null ? null : Seed(buffer);
        Assert.NotEmpty(Import(content, bin)); // the undamaged seed cooks, so damage reaches past the first check
        Damage.Sample(damage =>
        {
            try
            {
                Import(bin is null ? Damaged(content, damage) : content, bin is null ? null : Damaged(bin, damage));
            }
            catch (InvalidDataException)
            {
                // Refused: what a damaged model must do.
            }
        }, iter: 2000);
        if (model.EndsWith(".gltf", StringComparison.Ordinal))
        {
            var text = Encoding.UTF8.GetString(content);
            var numbers = Number().Matches(text).ToArray(); // CsCheck samples in parallel; a MatchCollection is lazy
            NumberDamage.Sample(swaps =>
            {
                var damaged = new StringBuilder(text);
                var chosen = swaps.Select(s => (Number: numbers[s.Number % numbers.Length], s.Value)).DistinctBy(s => s.Number.Index);
                foreach (var (number, value) in chosen.OrderByDescending(s => s.Number.Index)) // from the end: indices stay put
                {
                    damaged.Remove(number.Index, number.Length).Insert(number.Index, EdgeValues[value]);
                }

                try
                {
                    Import(Encoding.UTF8.GetBytes(damaged.ToString()), bin);
                }
                catch (InvalidDataException)
                {
                    // Refused.
                }
            }, iter: 2000);
        }
    }

    private static IReadOnlyList<CookedAsset> Import(byte[] content, byte[]? bin)
    {
        var output = new ImportOutput();
        GltfImporter.Import(
            AssetName.Parse("fuzz/model.gltf"),
            content,
            uri => uri == "accessors.bin" && bin is not null ? bin : throw new InvalidDataException($"No buffer '{uri}'."),
            uri => GltfImporter.Resolve(AssetName.Parse("fuzz/model.gltf"), uri),
            output,
            MaxDecodedBytes,
            MaxElements,
            static (_, bytes, _) => bytes.ToArray()); // as the nightly target: the reader, not stb_image
        return output.Assets;
    }

    // A JSON number outside a string: data URIs hold digits too.
    [GeneratedRegex("""(?<=[:\[,]\s*)-?\d+(\.\d+)?([eE][-+]?\d+)?(?=\s*[,\]}])""")]
    private static partial Regex Number();

    private static byte[] Seed(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "gltf-seeds", file));

    private static byte[] Damaged(byte[] seed, ((int Position, byte Value)[] Changes, int Cut) damage)
    {
        var bytes = seed[..Math.Max(0, seed.Length - damage.Cut)];
        foreach (var (position, value) in damage.Changes)
        {
            if (bytes.Length > 0)
            {
                bytes[position % bytes.Length] = value;
            }
        }

        return bytes;
    }
}
