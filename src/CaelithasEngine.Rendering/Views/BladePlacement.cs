using Brutal.Numerics;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// How many grass blades stand per square metre at a distance from the camera, as a share of the full density
/// <see cref="Rho0"/>: every blade to <see cref="Full"/>, then half as many per distance doubling (each twice as wide)
/// to <see cref="Knee"/>, then falling with the square of the distance to <see cref="Far"/>, past which none stand.
/// </summary>
/// <param name="Rho0">Blades per square metre where the Grass Field's density is 1, within <see cref="Full"/>.</param>
/// <param name="Full">Metres to which every blade stands.</param>
/// <param name="Knee">Metres to which the count halves per distance doubling.</param>
/// <param name="Far">Metres past which no blade stands.</param>
internal readonly record struct BladeDistances(float Rho0, float Full, float Knee, float Far)
{
    /// <summary>The distances for a Quality: High keeps 400 blades/m² to 3 m and none past 60 m, inside the grass's
    /// share on a laptop RTX 3070 (115 W) on the Edge walk too, where 5 m measured 0.03 ms over (nature-results-grass.md).</summary>
    public static BladeDistances Of(ScatterQuality quality) => quality switch
    {
        ScatterQuality.Low => new BladeDistances(200, 3, 9, 25),
        ScatterQuality.Medium => new BladeDistances(300, 4, 12, 40),
        ScatterQuality.Ultra => new BladeDistances(500, 6, 18, 80),
        _ => new BladeDistances(400, 3, 15, 60),
    };

    /// <summary>The share of <see cref="Rho0"/> that stands at <paramref name="distance"/> metres, from 1 down to 0.</summary>
    public float Share(float distance) =>
        distance <= Full ? 1
        : distance <= Knee ? Full / distance
        : distance <= Far ? Full / Knee * (Knee / distance) * (Knee / distance)
        : 0;
}

/// <summary>
/// The grass's cards by Quality: flower heads and fallen leaves grown from the same candidates as the blades, in bands
/// of the blades' roll below theirs, so their share is the blades' at every distance and never more (grass.slang).
/// </summary>
/// <param name="FlowerRho">Flower heads per m² at a full flowers byte: a drift's heart (0.4) holds 0.4 of it, 300 on
/// High, three times the Reference Set's estimate (the maintainer: "Do the third batch with yellower drifts and more
/// heads").</param>
/// <param name="LeafRho">Fallen leaves per m² at full litter on bare ground, fewer under grass by its density.</param>
/// <param name="FlowerFar">Metres past which no head stands: the drifts' colour carries them on (the maintainer:
/// "Heads to 40 m, then drift colour").</param>
/// <param name="LeafFar">Metres past which no fallen leaf lies; the ground's litter carries them on.</param>
internal readonly record struct CardDistances(float FlowerRho, float LeafRho, float FlowerFar, float LeafFar)
{
    /// <summary>The cards for a Quality: High keeps heads to 40 m and leaves to 20 m.</summary>
    public static CardDistances Of(ScatterQuality quality) => quality switch
    {
        ScatterQuality.Low => new CardDistances(450, 20, 20, 10),
        ScatterQuality.Medium => new CardDistances(600, 30, 30, 15),
        ScatterQuality.Ultra => new CardDistances(900, 50, 50, 25),
        _ => new CardDistances(750, 40, 40, 20),
    };
}

/// <summary>One blade a tile keeps (the CPU twin's output): its candidate, where it stands and why it was kept.</summary>
/// <param name="Candidate">Its candidate index in the tile, which sets its roll.</param>
/// <param name="U">Across the tile's quad along the field's rows, from 0 to 1.</param>
/// <param name="V">Across the tile's quad along the field's columns, from 0 to 1.</param>
/// <param name="Position">Its root on the drawn ground, in the Node's frame.</param>
/// <param name="Density">The Grass Field's density under it, bilinear over the texels.</param>
/// <param name="Roll">Its stratified roll, <c>(Candidate + u) / candidates</c>.</param>
/// <param name="Height">The Grass Field's height under it, metres.</param>
internal readonly record struct PlacedBlade(int Candidate, float U, float V, float3 Position, float Density, float Roll, float Height);

/// <summary>One card a tile keeps (the CPU twin's output): its candidate, where it lies, its kind (0 to 3 a flower head
/// of that Grass Field flower kind, 4 and 5 a fallen leaf), its roll, and its candidate's blade root, which its distance
/// is measured from.</summary>
internal readonly record struct PlacedCard(int Candidate, float U, float V, float3 Position, int Kind, float Roll, float3 Root);

/// <summary>
/// The CPU twin of grass.slang's tile and blade passes: which candidates of one tile stand as blades for a camera.
/// </summary>
/// <remarks>
/// <para>A tile is one quad of the Node's Surface Chunk, <see cref="TileTexels"/> Grass Field texels on a side. Its
/// candidates sit at hashed points of the quad, fixed on the Node's lattice, so they never move with the camera. A
/// candidate's roll is stratified, <c>(i + u) / N</c>, so the tile pass visits only the first
/// <see cref="Visited"/> candidates, those whose roll can pass at the tile's nearest point, and a blade kept far away
/// is kept nearer too.</para>
/// <para>The field arrives as the GPU reads it: two words a texel, density, height, flowers and flower kind in bytes
/// of the first and the kind weights in the second.</para>
/// </remarks>
internal static class BladePlacement
{
    /// <summary>Quads along a Node's side: one tile each.</summary>
    public const int Quads = SurfaceChunk.Quads;

    /// <summary>Texels along a Grass Field's side.</summary>
    public const int FieldSide = GrassField.Side;

    /// <summary>Texels along a tile's side.</summary>
    public const int TileTexels = GrassField.TexelsPerQuad;

    /// <summary>The most candidates a tile holds.</summary>
    public const int MaxCandidates = 1024;

    private const int Samples = Quads + 1;

    /// <summary>A tile's candidates: <see cref="BladeDistances.Rho0"/> times the quad's area, at least one.</summary>
    public static int Candidates(ReadOnlySpan<float3> ground, in BladeDistances distances, int x, int y)
    {
        Corners(ground, x, y, out var p00, out var p10, out var p01, out var p11);
        var area = (0.5f * Length(Cross(p10 - p00, p11 - p00))) + (0.5f * Length(Cross(p11 - p00, p01 - p00)));
        return Math.Clamp((int)MathF.Round(distances.Rho0 * area), 1, MaxCandidates);
    }

    /// <summary>The candidates the tile pass visits: those whose roll can pass at the quad's nearest point.</summary>
    public static int Visited(ReadOnlySpan<float3> ground, in BladeDistances distances, int x, int y, float3 camera, int candidates)
    {
        Corners(ground, x, y, out var p00, out var p10, out var p01, out var p11);
        var low = Min(Min(p00, p10), Min(p01, p11));
        var high = Max(Max(p00, p10), Max(p01, p11));
        var outside = Max(Max(low - camera, camera - high), default);
        var share = distances.Share(Length(outside));
        return Math.Min(candidates, (int)MathF.Ceiling((candidates * share) + 1e-3f));
    }

    /// <summary>Writes the blades tile <c>(x, y)</c> keeps for a camera into <paramref name="into"/> and returns how many.</summary>
    /// <param name="field">The Grass Field, <see cref="FieldSide"/> squared texels as the GPU reads them.</param>
    /// <param name="ground">The Node's drawn ground points, <c>Quads + 1</c> squared, in its frame.</param>
    /// <param name="distances">The density by distance.</param>
    /// <param name="node">The Node's hash, which seeds its candidates.</param>
    /// <param name="x">The tile's quad along the rows.</param>
    /// <param name="y">The tile's quad along the columns.</param>
    /// <param name="camera">The camera in the Node's frame.</param>
    /// <param name="into">At least <see cref="MaxCandidates"/> blades.</param>
    public static int Place(
        ReadOnlySpan<uint2> field, ReadOnlySpan<float3> ground, in BladeDistances distances, uint node, int x, int y, float3 camera, Span<PlacedBlade> into)
    {
        var candidates = Candidates(ground, distances, x, y);
        var visited = Visited(ground, distances, x, y, camera, candidates);
        var tile = Hash(node, (uint)((y * Quads) + x));
        var count = 0;
        for (var i = 0; i < visited; i++)
        {
            var h = Hash(tile, (uint)i);
            var roll = (i + Unit(h)) / candidates;
            h = Hash(h, 1);
            var u = Unit(h);
            h = Hash(h, 2);
            var v = Unit(h);
            Texel(field, (x + u) * TileTexels, (y + v) * TileTexels, out var density, out var height);
            var root = OnGround(ground, x, y, u, v);
            // The GPU keeps no blade under 1 cm, which would sink to nothing.
            if (density > 0 && height > 0.01f && roll < distances.Share(Length(root - camera)) * density)
            {
                into[count++] = new PlacedBlade(i, u, v, root, density, roll, height);
            }
        }

        return count;
    }

    /// <summary>
    /// Writes the cards tile <c>(x, y)</c> keeps for a camera into <paramref name="into"/> and returns how many: from the
    /// blades' own candidates and rolls, in the bands below theirs that the field's flowers and litter give, as
    /// grass.slang's blade pass decides them.
    /// </summary>
    /// <param name="field">The Grass Field, <see cref="FieldSide"/> squared texels as the GPU reads them.</param>
    /// <param name="ground">The Node's drawn ground points, <c>Quads + 1</c> squared, in its frame.</param>
    /// <param name="distances">The blades' density by distance.</param>
    /// <param name="cards">The cards' densities and far distances.</param>
    /// <param name="node">The Node's hash, which seeds its candidates.</param>
    /// <param name="x">The tile's quad along the rows.</param>
    /// <param name="y">The tile's quad along the columns.</param>
    /// <param name="camera">The camera in the Node's frame.</param>
    /// <param name="into">At least <see cref="MaxCandidates"/> cards.</param>
    public static int PlaceCards(
        ReadOnlySpan<uint2> field, ReadOnlySpan<float3> ground, in BladeDistances distances, in CardDistances cards, uint node, int x, int y, float3 camera,
        Span<PlacedCard> into)
    {
        var candidates = Candidates(ground, distances, x, y);
        var visited = Visited(ground, distances, x, y, camera, candidates);
        var tile = Hash(node, (uint)((y * Quads) + x));
        var count = 0;
        for (var i = 0; i < visited; i++)
        {
            var h = Hash(tile, (uint)i);
            var roll = (i + Unit(h)) / candidates;
            h = Hash(h, 1);
            var u = Unit(h);
            h = Hash(h, 2);
            var v = Unit(h);
            var fx = (x + u) * TileTexels;
            var fy = (y + v) * TileTexels;
            Texel(field, fx, fy, out var density, out _);
            var root = OnGround(ground, x, y, u, v);
            var distance = Length(root - camera);
            // Flowers at the corner texel the density's bilinear read starts from, litter at the nearest, as the shader reads them.
            var corner = field[(Math.Min((int)fy, FieldSide - 2) * FieldSide) + Math.Min((int)fx, FieldSide - 2)];
            var nearest = field[((int)MathF.Round(fy, MidpointRounding.AwayFromZero) * FieldSide) + (int)MathF.Round(fx, MidpointRounding.AwayFromZero)];
            var flowerDensity = cards.FlowerRho / distances.Rho0 * ((corner.X >> 16) & 0xFF) * (1f / 255);
            var leafDensity = cards.LeafRho / distances.Rho0 * (nearest.Y >> 24) * (1f / 255) * (1 - density);
            var share = distances.Share(distance);
            var flower = distance < cards.FlowerFar && roll < share * flowerDensity;
            var leaf = !flower && distance < cards.LeafFar && roll < share * (flowerDensity + leafDensity);
            if (!flower && !leaf)
            {
                continue;
            }

            // The blade's own hashes before the card's: its kind, its look, its colour.
            h = Hash(Hash(Hash(Hash(h, 8), 3), 4), 5);
            var ch = Hash(h, 11);
            var cu = Unit(ch);
            var cv = Unit(Hash(ch, 1));
            var kind = flower ? (int)Math.Min((corner.X >> 24) & 0xFF, 3) : 4 + (int)(Hash(ch, 2) & 1);
            into[count++] = new PlacedCard(i, cu, cv, OnGround(ground, x, y, cu, cv), kind, roll, root);
        }

        return count;
    }

    /// <summary>The ground point at <c>(u, v)</c> of quad <c>(x, y)</c>, on the triangle the renderer draws.</summary>
    public static float3 OnGround(ReadOnlySpan<float3> ground, int x, int y, float u, float v)
    {
        Corners(ground, x, y, out var p00, out var p10, out var p01, out var p11);
        return OnQuad(p00, p10, p01, p11, u, v);
    }

    /// <summary>The same point from the quad's four corners.</summary>
    public static float3 OnQuad(float3 p00, float3 p10, float3 p01, float3 p11, float u, float v) =>
        u >= v ? p00 + ((p10 - p00) * u) + ((p11 - p10) * v) : p00 + ((p11 - p01) * u) + ((p01 - p00) * v);

    /// <summary>A 32-bit hash of two words (PCG's output on a combined state), as grass.slang's.</summary>
    public static uint Hash(uint a, uint b)
    {
        var state = ((a ^ (b * 0x9E3779B9u)) * 747796405u) + 2891336453u;
        var word = ((state >> (int)((state >> 28) + 4)) ^ state) * 277803737u;
        return (word >> 22) ^ word;
    }

    // The top 24 bits as a float in [0, 1).
    private static float Unit(uint h) => (h >> 8) * (1f / 16777216);

    // The field's density and height at a texel position, bilinear.
    internal static void Texel(ReadOnlySpan<uint2> field, float fx, float fy, out float density, out float height)
    {
        var i = Math.Min((int)fx, FieldSide - 2);
        var j = Math.Min((int)fy, FieldSide - 2);
        var tx = fx - i;
        var ty = fy - j;
        var a = field[(j * FieldSide) + i].X;
        var b = field[(j * FieldSide) + i + 1].X;
        var c = field[((j + 1) * FieldSide) + i].X;
        var d = field[((j + 1) * FieldSide) + i + 1].X;
        density = Bilinear(a & 0xFF, b & 0xFF, c & 0xFF, d & 0xFF, tx, ty) * (1f / 255);
        height = Bilinear((a >> 8) & 0xFF, (b >> 8) & 0xFF, (c >> 8) & 0xFF, (d >> 8) & 0xFF, tx, ty) * GrassFieldTexel.HeightStep;
    }

    private static float Bilinear(uint a, uint b, uint c, uint d, float tx, float ty)
    {
        var top = a + ((float)b - a) * tx;
        var bottom = c + ((float)d - c) * tx;
        return top + ((bottom - top) * ty);
    }

    private static void Corners(ReadOnlySpan<float3> ground, int x, int y, out float3 p00, out float3 p10, out float3 p01, out float3 p11)
    {
        p00 = ground[(y * Samples) + x];
        p10 = ground[(y * Samples) + x + 1];
        p01 = ground[((y + 1) * Samples) + x];
        p11 = ground[((y + 1) * Samples) + x + 1];
    }

    private static float3 Cross(float3 a, float3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static float Length(float3 v) => MathF.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));

    private static float3 Min(float3 a, float3 b) => new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Min(a.Z, b.Z));

    private static float3 Max(float3 a, float3 b) => new(MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y), MathF.Max(a.Z, b.Z));
}
