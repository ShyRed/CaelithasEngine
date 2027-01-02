using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The input of the <see cref="TackGenerator"/>: an animal and what it wears.</summary>
/// <param name="Animal">The animal, as the <see cref="AnimalGenerator"/> takes it.</param>
/// <param name="Tack">What it wears.</param>
[VisualOutput]
public readonly record struct TackRecipe(AnimalRecipe Animal, TackPlan Tack) : IRecipe
{
    /// <summary>The hair it wears as a mesh of its own: lines lie over it. Null, the default, for none.</summary>
    public HairPlan? Hair { get; init; }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        Animal.Write(ref writer);
        Tack.Write(ref writer);
        writer.Write(Hair is not null);
        Hair?.Write(ref writer);
    }
}

/// <summary>Tack as a mesh, the bones its lines swing by, and where a rider goes, from a <see cref="TackGenerator"/>.</summary>
/// <param name="Mesh">The tack, on the bones of <paramref name="Skeleton"/>. The vertex colour is the leather's, the wool's or the iron's own, linear; the materials' textures are grey.</param>
/// <param name="Skeleton">The animal's bones, unchanged and first, and after them the lines'.</param>
/// <param name="Names">What they are all called.</param>
/// <param name="Lines">What hangs: the plan's lines, then each saddle's stirrups, the left one of a pair first.</param>
/// <param name="Seats">Where riders sit, one for each saddle with a <see cref="TackSaddle.Seat"/>, in the order of the plan.</param>
/// <param name="Body">The body beneath as capsules on its bones, as far as lines can reach it.</param>
public sealed record TackBundle(MeshBundle Mesh, Skeleton Skeleton, BoneNames Names, ImmutableArray<TackHanging> Lines, ImmutableArray<TackRider> Seats, ImmutableArray<BodyCapsule> Body);

/// <summary>One line of a <see cref="TackBundle"/>: bones that hang one on another.</summary>
/// <param name="Name">What it is called, such as "left rein".</param>
/// <param name="Bones">Its bones' names, from where it hangs.</param>
/// <param name="Tip">From the last one's joint to its end: where it is held, or the middle of what a foot stands on.</param>
/// <param name="Radii">How far each bone keeps off the body, in metres.</param>
public sealed record TackHanging(string Name, ImmutableArray<string> Bones, Vector3 Tip, ImmutableArray<float> Radii)
{
    /// <summary>1 for one on the left, -1 on the right, 0 in the middle.</summary>
    public int Side { get; init; }

    /// <summary>Which of the <see cref="TackBundle.Seats"/> its rider sits on, who holds it or stands in it; -1 for nobody.</summary>
    public int Seat { get; init; } = -1;

    /// <summary>Whether its last bone is a stirrup's iron.</summary>
    public bool IsStirrup { get; init; }

    /// <summary>The bone its other end lies on as long as no one holds it; null for one that hangs free.</summary>
    public string? HeldOn { get; init; }

    /// <summary>Where, from that bone's joint, in the body's axes at rest.</summary>
    public Vector3 HeldAt { get; init; }
}

/// <summary>Where a rider goes on a saddle. Places are from the bone's joint, in the body's axes at rest, in metres.</summary>
/// <param name="Saddle">The saddle's name.</param>
/// <param name="Bone">The bone all of it is on.</param>
/// <param name="At">Where they sit: the seat's top under the middle of the hips.</param>
/// <param name="Hands">Where the hands are, the left one first; empty for somebody who holds nothing.</param>
/// <param name="Feet">Where the soles go in the stirrups, the left one first; empty without any.</param>
/// <param name="On">How one gets on at the left; the right is the same mirrored.</param>
public sealed record TackRider(string Saddle, string Bone, Vector3 At, ImmutableArray<Vector3> Hands, ImmutableArray<Vector3> Feet, TackWayOn On);

/// <summary>What a rider has to get over onto a saddle from the left, measured on skin and saddle. Places are as in <see cref="TackRider"/>.</summary>
/// <param name="Stand">Where they stand before it, on the ground beneath the body at rest: under the stirrup, as far out as their legs want it.</param>
/// <param name="Clear">How high what a leg swings over behind the seat is, above <see cref="TackRider.At"/>: cantle, croup, spikes.</param>
/// <param name="Wide">How far out the side reaches beside the seat, with what it wears.</param>
/// <param name="Ahead">A hold on top of the body before the saddle, for the hand of this side: a mane, a neck.</param>
/// <param name="Front">A hold on top of the saddle's front, for the other hand.</param>
public sealed record TackWayOn(Vector3 Stand, float Clear, float Wide, Vector3 Ahead, Vector3 Front);

/// <summary>The Generator of what a body wears to be ridden, led or loaded (docs/design/tack.md): a mesh laid on its own skin, and the bones its reins and stirrups swing by. All of its output is for looks.</summary>
/// <remarks>What is hard sits on one bone; pad, flaps and straps go with the skin beneath them. The animal's own mesh and bones stay as they are.</remarks>
/// <example>
/// <code>
/// var tack = new TackGenerator().Generate(new TackRecipe(horse, TackPlan.Riding), context);
/// var swings = new SwingingChains(tack.Skeleton, tack.Names, ChainPlan.Of(tack));
/// var seated = new Seated(rider.Skeleton, rider.Names, Seat.Of(tack));
/// </code>
/// </example>
[Deterministic]
public sealed class TackGenerator : Generator<TackRecipe, TackBundle>
{
    /// <summary>The material slot of leather, and of a pack saddle's wood: for <c>MaterialTemplate.Leather</c>.</summary>
    public const uint Leather = 0;

    /// <summary>The material slot of the pad: for <c>MaterialTemplate.Wool</c>.</summary>
    public const uint Wool = 1;

    /// <summary>The material slot of rings, buckles and stirrups: for <c>MaterialTemplate.Metal</c>.</summary>
    public const uint Iron = 2;

    private static ReadOnlySpan<float> Switches => [0.22f, 0.08f, 0.035f, 0];

    private static ReadOnlySpan<float> Errors => [0, 0.004f, 0.012f, 0.04f];

    /// <inheritdoc/>
    public override string Id => "tack";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override int LookRevision => 3;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The animal's plan is broken, or the tack lies on a part it hasn't, has a number out of its range, or runs over something that sticks out.</exception>
    public override TackBundle Generate(in TackRecipe recipe, in GenContext context)
    {
        ArgumentNullException.ThrowIfNull(recipe.Tack);
        recipe.Tack.Validate([.. recipe.Animal.Plan.Parts.Select(static part => part.Name)]);
        return Make(recipe, new AnimalGenerator().Generate(recipe.Animal, context), context);
    }

    [VisualOutput]
    private static TackBundle Make(in TackRecipe recipe, Animal animal, in GenContext context)
    {
        var lay = new TackLay(recipe.Tack, new AnimalWearer(recipe.Animal, animal, recipe.Hair), recipe.Hair is not null, context);
        var (bones, names) = (animal.Skeleton.Bones.ToBuilder(), animal.Names.All.ToBuilder());
        context.PausePoint();
        var lines = lay.Hang(bones, names, context);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var most = new int[levels.Length];
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            var pieces = lay.Lay(level);
            var mesh = MeshDraft.Take(new GenScratch((1024 * pieces.Vertices) + (2 << 20)), (2 * pieces.Vertices) + 8, (3 * pieces.Triangles) + 24);
            pieces.Into(ref mesh);
            mesh.Tangents();
            levels[level] = mesh.ToDetailLevel(Errors[level], Switches[level]);
            most[level] = levels[level].Triangles;
        }

        var skeleton = new Skeleton(bones.ToImmutable(), animal.Skeleton.Legs, animal.Skeleton.Head);
        return new TackBundle(MeshBundle.Create(levels, new DetailBudgets(most[0], most[1], most[2], most[3]), PhysicsDescription.None, joints: skeleton.Joints), skeleton, new BoneNames(names.ToImmutable()), lines, lay.Riders(levels[0]), lay.Body(bones));
    }
}
