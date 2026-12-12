using Brutal.Numerics;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// Builds one of the CPU reference Atmosphere tables for Earth on one thread: <c>Atmosphere.Transmittance</c>
/// (256 × 64), <c>Atmosphere.MultiScattering</c> (32 × 32 × 64 directions) and <c>Atmosphere.SkyView</c>
/// (192 × 108, a 60° sun). The reference is the GPU tables' oracle, never a frame's work; this times its build.
/// </summary>
internal sealed class AtmosphereTable(AtmosphereTable.Table table) : Benchmark
{
    /// <summary>Which table a benchmark builds.</summary>
    public enum Table
    {
        /// <summary>The transmittance table.</summary>
        Transmittance,

        /// <summary>The multi-scattering table.</summary>
        MultiScattering,

        /// <summary>The sky-view table.</summary>
        SkyView,
    }

    private readonly double3[] _transmittance = new double3[AtmosphereReference.TransmittanceWidth * AtmosphereReference.TransmittanceHeight];
    private readonly double3[] _multiScattering = new double3[AtmosphereReference.MultiScatteringSize * AtmosphereReference.MultiScatteringSize];
    private readonly double3[] _skyView = new double3[AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight];

    /// <summary>The three benchmarks.</summary>
    public static Benchmark[] All() => [new AtmosphereTable(Table.Transmittance), new AtmosphereTable(Table.MultiScattering), new AtmosphereTable(Table.SkyView)];

    public override string Name => "Atmosphere." + table;

    public override void Setup(BenchContext context)
    {
        var earth = AtmosphereDesc.Earth;
        AtmosphereReference.Transmittance(earth, _transmittance);
        AtmosphereReference.MultiScattering(earth, _transmittance, _multiScattering);
    }

    public override void Invoke()
    {
        var earth = AtmosphereDesc.Earth;
        switch (table)
        {
            case Table.Transmittance:
                AtmosphereReference.Transmittance(earth, _transmittance);
                break;
            case Table.MultiScattering:
                AtmosphereReference.MultiScattering(earth, _transmittance, _multiScattering);
                break;
            default:
                AtmosphereReference.SkyView(earth, _transmittance, _multiScattering, earth.GroundRadius + 2, sunCosZenith: 0.5, sunIlluminance: 128_000, _skyView);
                break;
        }
    }
}
