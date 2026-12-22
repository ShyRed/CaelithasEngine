// The nightly's check of #317, published as NativeAOT and started many times: four workers make a process's first calls
// into Slang at once, as a cold start's do. NativeAOT binds a native library by other code than CoreCLR, so no test under
// `dotnet test` can fail on it, and a CI runner's four cores give the game one shader worker, which never races.
// Only the nightly builds this file: a change to the types it uses can break it there and not in a pull request.
#:project ../../src/CaelithasEngine.Rendering/CaelithasEngine.Rendering.csproj
#:property RestorePackagesWithLockFile=false
#:property PublishAot=true
#:property AssemblyName=shader-start

using System.Diagnostics.CodeAnalysis;
using System.Text;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging.Abstractions;

const int Workers = 4;

// Off: nothing is read or written, so every start compiles.
var cache = new AssetCache(
    new AssetCacheOptions { Directory = Path.GetTempPath(), Mode = AssetCacheMode.Off }, NullLogger.Instance, TimeProvider.System);
var compiler = new ShaderCompiler([new OneShader()], cache, NullLogger.Instance, new ShaderCompilerOptions { MaxWorkers = Workers });
var requests = Enumerable.Range(0, Workers).Select(i => new ShaderRequest("fill.slang", "main") { Defines = [new("VALUE", $"{i}")] });

var failed = compiler.CompileAll([.. requests]).Where(shader => !shader.Succeeded).ToList();
foreach (var shader in failed)
{
    Console.Error.WriteLine($"{shader.Request} failed: {shader.Diagnostics}");
}

return failed.Count == 0 ? 0 : 1;

internal sealed class OneShader : IAssetSource
{
    private static readonly byte[] Source = Encoding.UTF8.GetBytes("""
        RWStructuredBuffer<uint> target;
        [shader("compute")] [numthreads(1, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID) { target[id.x] = VALUE; }
        """);

    public string Description => "the check's shader";

    public bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = name.Value == "fill.slang" ? Source : null;
        return bytes is not null;
    }

    public IEnumerable<AssetName> List() => [AssetName.Parse("fill.slang")];
}
