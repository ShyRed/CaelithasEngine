using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>
/// The mesh of an <see cref="AnimalMeshRecipe"/>'s animal: one closed mesh that bends on the bones of the <see cref="AnimalGenerator"/>'s, in
/// four Detail Levels (docs/design/animals.md). It takes two or three seconds of a worker. Visual Output: nothing of it decides a game's rules.
/// </summary>
/// <remarks>Which bones a place on the skin hangs on follows from which part made it and where along it that is, so no weights are painted.</remarks>
[Deterministic]
public sealed class AnimalMeshGenerator : Generator<AnimalMeshRecipe, MeshBundle>
{
    // A cell of the grid it is meshed on, as a share of the height: a lower leg is four across. A finer mesh has smaller ones (AnimalMeshRecipe.Fineness).
    private const double Cell = 0.0095;

    // How far from the middle, as a share of the height, a left limb still has a say on the right, and the other way round.
    internal const double Middle = 0.03;

    /// <summary>The most triangles of an animal's Detail Levels, at a <see cref="AnimalMeshRecipe.Fineness"/> of 1.</summary>
    public static DetailBudgets Budgets => new(8_000, 3_000, 1_000, 400);

    /// <summary>The most triangles of the Detail Levels of a finer mesh: they grow with the square of its fineness, and the coarsest, which is only seen far off, with the fineness alone.</summary>
    /// <param name="fineness">The recipe's <see cref="AnimalMeshRecipe.Fineness"/>.</param>
    public static DetailBudgets BudgetsAt(float fineness)
    {
        var more = (double)fineness * fineness;
        return new((int)(Budgets.Level0 * more), (int)(Budgets.Level1 * more), (int)(Budgets.Level2 * more), (int)(Budgets.Level3 * (double)fineness));
    }

    /// <inheritdoc/>
    public override string Id => "animal-mesh";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override int LookRevision => 6;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The plan is broken, a part is too thin to mesh, or the coat names a part the plan hasn't.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The height, the girth, the variety, gravity or the fineness is out of range.</exception>
    public override MeshBundle Generate(in AnimalMeshRecipe recipe, in GenContext context)
    {
        if (!(recipe.Fineness is >= 1 and <= 2.5f))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Fineness, "An animal's mesh is 1 to 2.5 times as fine as usual.");
        }

        // First, so that a broken plan is refused before the mesh is made.
        var animal = recipe.Animal;
        var grown = new AnimalGenerator().Generate(animal, context);
        var plan = animal.Plan;
        var layout = new AnimalLayout(plan);
        recipe.Hair?.Validate(plan);
        var body = ShapeOf(animal, layout, recipe.Hair, recipe.Fineness, recipe.Eyes);
        var (height, _) = animal.Own();
        var paint = recipe.Coat is { } coat ? new Paint(coat, animal, height, layout, recipe.Fineness) : null;
        if (recipe.Eyes is { } eyes)
        {
            eyes.Validate();
            var whole = new AnimalEyeRecipe(animal, eyes);
            var (left, right) = (new AnimalEye(whole, grown, layout, body, null, 1).Socket, new AnimalEye(whole, grown, layout, body, null, -1).Socket);
            body.Cut(left, 0.3f * eyes.Radius * (float)height);
            body.Cut(right, 0.3f * eyes.Radius * (float)height);
        }

        var budgets = BudgetsAt(recipe.Fineness);
        var level0 = body.ToMesh(new ShapeMeshing { Cell = (float)(Cell * height / recipe.Fineness), MaxTriangles = budgets.Of(0) }, context);
        Span<PartShare> shares = stackalloc PartShare[ShapeDraft.MaxParts];
        Span<double> weights = stackalloc double[Skeleton.MaxBones];
        Span<(int Bone, float Weight)> carried = stackalloc (int Bone, float Weight)[Skeleton.MaxBones];
        for (var v = 0; v < level0.VertexCount; v++)
        {
            weights.Clear();
            var at = level0.Vertices[v].Position;
            var given = shares[..body.At(at, shares)];
            Split(layout, given, at.X / (2 * Middle * height));
            Weigh(plan, layout, given, weights);
            var count = 0;
            for (var bone = 0; bone < weights.Length; bone++)
            {
                if (weights[bone] > 0)
                {
                    carried[count++] = (bone, (float)weights[bone]);
                }
            }

            level0.Weigh(v, BoneWeights.Of(carried[..count]));
            if (paint is not null)
            {
                ref var vertex = ref level0.Vertices[v];
                vertex = vertex with { Color = paint.At(layout, given, at) };
            }
        }

        var bundle = SolidMesh.Levels(ref level0, budgets, PhysicsDescription.None, context, joints: grown.Skeleton.Joints);
        return recipe.Coat is { MetresPerTile: not 0 } hair ? bundle.WithUvsAlong(body, hair.MetresPerTile) : bundle;
    }

    // The animal as a Shape, one part a limb and in their order.
    internal static ShapeDraft ShapeOf(in AnimalRecipe recipe, AnimalLayout layout, HairPlan? hair = null, float fineness = 1, AnimalEyes? eyes = null)
    {
        var (height, _) = recipe.Own();
        var body = new ShapeDraft();
        foreach (var limb in layout.Limbs)
        {
            var part = recipe.Plan.Parts[limb.Part];
            var sections = part.Name == eyes?.Part ? [.. part.Sections.Select(section => section with { Side = section.Side - eyes.Radius })] : part.Sections;
            _ = body.Add(LoftOf(recipe, limb, sections, hair?.CoreOf(part.Name) ?? 1, part.EndsFlat ? LoftEnds.Flat : LoftEnds.Round), limb.Onto, (float)(part.Blend * height), (float)(part.Reach * height));
        }

        // After all parts, so that nothing that is added later fills them.
        foreach (var limb in layout.Limbs)
        {
            foreach (var hollow in recipe.Plan.Parts[limb.Part].Hollows.Where(hollow => hollow.Fineness <= fineness))
            {
                body.Cut(LoftOf(recipe, limb, hollow.Sections), (float)(hollow.Blend * height));
            }
        }

        return body;
    }

    // One of its limbs, so much thinner than the plan has it, but never thinner than the coarsest grid can hold.
    internal static Loft LoftOf(in AnimalRecipe recipe, in AnimalLayout.Limb limb, float core)
    {
        var part = recipe.Plan.Parts[limb.Part];
        return LoftOf(recipe, limb, part.Sections, core, part.EndsFlat ? LoftEnds.Flat : LoftEnds.Round);
    }

    // Any cross-sections on the side of one of its limbs.
    internal static Loft LoftOf(in AnimalRecipe recipe, in AnimalLayout.Limb limb, ImmutableArray<AnimalSection> sections, float core = 1, LoftEnds ends = LoftEnds.Round)
    {
        var (height, girth) = recipe.Own();
        var stations = new Station[sections.Length];
        for (var s = 0; s < stations.Length; s++)
        {
            var section = sections[s];
            var (ahead, up) = ((double)section.UpperAhead - section.LowerAhead, (double)section.UpperUp - section.LowerUp);
            var tall = Math.Sqrt((ahead * ahead) + (up * up));
            var centre = new Vector3(
                (float)(limb.Side * section.Side * height), (float)((section.UpperUp + section.LowerUp) * height / 2), (float)((section.UpperAhead + section.LowerAhead) * height / 2));
            var half = Thinner(tall * height / 2);
            stations[s] = new Station(centre, new Vector3(0, (float)(up / tall), (float)(ahead / tall)), half, half, Thinner(section.Wide * height * (limb.Part == 0 ? girth : 1)), 0.25f);
        }

        return new Loft(stations, ends);

        float Thinner(double thick) => (float)Math.Min(thick, Math.Max(thick * core, 1.05 * Cell * height));
    }

    // Where the trunk is near, both legs of a pair have a say, on the shank of either too. So each loses its own across the middle.
    internal static void Split(AnimalLayout layout, Span<PartShare> shares, double left)
    {
        for (var i = 0; i < shares.Length; i++)
        {
            var limb = layout.Limbs[shares[i].Part];
            if (limb.IsPaired)
            {
                shares[i] = shares[i] with { Share = (float)(shares[i].Share * Smooth(0.5 + (limb.Side * left))) };
            }
        }
    }

    internal static void Weigh(AnimalPlan plan, AnimalLayout layout, ReadOnlySpan<PartShare> shares, Span<double> weights)
    {
        foreach (var share in shares)
        {
            // Under a thigh lies the trunk, a hand's breadth below the skin. It would hold half of the thigh back, so it gives way to
            // what grows from it, the more so the further along that is.
            double own = share.Share;
            foreach (var other in shares)
            {
                if (layout.Limbs[other.Part].Onto == share.Part)
                {
                    own *= 1 - (Smooth(other.Along / 2.0) * Smooth(1.4 * other.Share / (other.Share + share.Share)));
                }
            }

            var limb = layout.Limbs[share.Part];
            double along = share.Along;
            if (plan.Parts[limb.Part] is { Crest: { } crest } part)
            {
                // It has no bones: it hangs on those of what it lies along.
                along = crest.From + ((crest.To - crest.From) * Math.Clamp(along / (part.Sections.Length - 1), 0, 1));
                limb = layout.Limbs[limb.Onto];
            }

            var joints = plan.Parts[limb.Part].Joints;
            var behind = Smooth(Math.Abs(share.Around) / Math.PI);
            var bone = limb.Parent;
            foreach (var joint in joints)
            {
                var past = Smooth((along - joint.Along - (joint.Later * behind) + joint.Bend) / (2 * joint.Bend));
                if (bone >= 0)
                {
                    weights[bone] += own * (1 - past);
                    own *= past;
                }

                bone = bone < limb.FirstBone ? limb.FirstBone : bone + 1;
            }

            weights[bone] += own;
        }
    }

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }

    // The coat at a place: each part's colour there by its say, and brightness that varies from tuft to tuft, longer along the body than across.
    [VisualOutput]
    internal sealed class Paint
    {
        private readonly AnimalCoat _coat;
        private readonly CoatZone[][] _zones;
        private readonly Fbm _tufts;
        private readonly double _height;
        private readonly Vector3 _own;
        private readonly List<(Loft Hollow, Vector3 Colour)> _hollows = [];

        public Paint(AnimalCoat coat, in AnimalRecipe animal, double height, AnimalLayout layout, float fineness)
        {
            var parts = animal.Plan.Parts;
            foreach (var zone in coat.Zones)
            {
                if (!parts.Any(part => part.Name == zone.Part))
                {
                    throw new ArgumentException($"The coat has a zone on \"{zone.Part}\", and the plan has no such part. It has {string.Join(", ", parts.Select(static part => part.Name))}.", nameof(coat));
                }
            }

            var own = animal.Seed.Derive("coat");
            _coat = coat;
            _zones = [.. parts.Select(part => coat.Zones.Where(zone => zone.Part == part.Name && !zone.IsInside).ToArray())];
            foreach (var limb in layout.Limbs)
            {
                foreach (var zone in coat.Zones.Where(zone => zone.IsInside && zone.Part == parts[limb.Part].Name))
                {
                    foreach (var hollow in parts[limb.Part].Hollows.Where(hollow => hollow.Fineness <= fineness))
                    {
                        _hollows.Add((LoftOf(animal, limb, hollow.Sections), zone.Colour));
                    }
                }
            }

            _tufts = new Fbm(own.Derive("tufts"), octaves: 3, frequency: 9, amplitude: 1);
            _height = height;
            _own = (float)(1 + (coat.Variety * ((2 * own.ToUnitDouble()) - 1))) * Vector3.Lerp(Vector3.One, coat.Other, own.At(1).ToUnitSingle());
        }

        public uint At(AnimalLayout layout, ReadOnlySpan<PartShare> shares, Vector3 at) => Rgba(ColourAt(layout, shares, at));

        public Vector3 ColourAt(AnimalLayout layout, ReadOnlySpan<PartShare> shares, Vector3 at)
        {
            var (sum, whole) = (Vector3.Zero, 0f);
            foreach (var share in shares)
            {
                var limb = layout.Limbs[share.Part];
                var colour = _coat.Colour;
                foreach (var zone in _zones[limb.Part])
                {
                    // Around counts to the right of a part, which is towards the other one for the left of a pair.
                    colour = Vector3.Lerp(colour, zone.Colour, (float)zone.At(share.Along, limb.Side * share.Around / Math.PI, limb.IsPaired));
                }

                (sum, whole) = (sum + (colour * share.Share), whole + share.Share);
            }

            foreach (var (hollow, inside) in _hollows)
            {
                // The wall of a hollow lies on its form, the skin around it farther off.
                sum = Vector3.Lerp(sum, inside * whole, (float)Smooth(1.5 - (hollow.Distance(at.X, at.Y, at.Z) / (0.003 * _height))));
            }

            var tuft = _tufts.Sample(new double3(at.X, at.Y, 0.55 * at.Z) / _height);
            return sum * _own * ((float)Math.Max(0, 1 + (_coat.Mottle * tuft)) / whole);
        }

        public static uint Rgba(Vector3 colour) => Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF000000;

        private static uint Byte(float value) => (uint)Math.Clamp((value * 255) + 0.5f, 0, 255);
    }
}
