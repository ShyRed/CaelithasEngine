using System.Globalization;
using System.Security.Cryptography;

namespace CaelithasEngine.Cook.Humans;

/// <summary><c>Cook --human-base</c>: writes the packed body and its Provenance into the Procedural package's Assets.</summary>
internal static class HumanBaseCommand
{
    public const string Option = "--human-base";

    private const string Asset = "engine/humans/body.bin";
    private const string Provenance = "provenance-human-body.json";

    public static int Run(IReadOnlyList<string> args, TextWriter output)
    {
        string? folder = null, source = null, assets = null;
        for (var i = 0; i < args.Count; i += 2)
        {
            var value = i + 1 < args.Count ? args[i + 1] : null;
            switch (args[i])
            {
                case Option when value is not null: folder = value; break;
                case "--source" when value is not null: source = value; break;
                case "--out" when value is not null: assets = value; break;
                default: return BadUsage($"{args[i]} isn't an option here, or needs a value.");
            }
        }

        if (folder is null || source is null || assets is null)
        {
            return BadUsage($"{Option} needs the folder with MakeHuman's data, --source with the address and commit it is from, and --out with the Assets folder.");
        }

        try
        {
            var (asset, sources) = HumanBaseImport.Pack(folder);
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(asset));
            var path = Path.Combine(assets, Asset);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, asset);
            File.WriteAllBytes(Path.Combine(assets, Provenance), new HumanProvenance(Asset, sha256, source, sources).ToJson());
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Packed {sources.Count} files into {path}: {asset.Length} bytes, sha256 {sha256}."));
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            output.WriteLine(exception.Message);
            return 1;
        }

        int BadUsage(string problem)
        {
            output.WriteLine(problem);
            output.WriteLine(CookCommand.Usage);
            return 2;
        }
    }
}
