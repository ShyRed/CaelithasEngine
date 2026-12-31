using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The sun's shadows (docs/design/sun-shadows.md): SunShadows fits and snaps the cascades on the CPU, ShadowMaps holds
// them on the GPU. Each cascade drawn this Frame is one more cull view after the Views: its constants, group transforms
// and part of the work buffer follow theirs, and the cull pass culls it right after the Views' early phase, with the
// same commands and compaction. The shadows pass then draws each into its layer, depth only: its instances' solid
// buckets with no fragment shader, its cut-outs with their coverage, its Impostors as cards turned to the sun, and the
// terrain's Nodes the first View selected, in view or not (TerrainDraw.PrepareShadows).
//
// Cascade 0 draws whole every Frame, in the shadow mode, swaying, unless its casters stand still too
// (ShadowSettings.StillNear). Every other cascade is cached (SunShadows): still casters (Impostors, Caster Levels,
// last levels, the rest pose, terrain with its morph pinned) in a layer that wraps, so a scroll moves no texel. It
// redraws only what InvalidateCasters and the scroll make dirty: the cached mode culls the casters over its dirty
// rects, from the slices whose bounds reach them, and the pass clears the rects' pieces and draws those casters once
// per wrap quadrant a piece lies in. Every View's receivers read the maps in set 1.
//
// While something moves in a cached cascade it is split (SunShadows.Split): what stands still is cached in its Still Map
// (StillMaps), in the way above, and the map that is read takes a mover's rects from there and draws the movers over them.
// So such a cascade may be two cull views in a Frame, one a part (CasterPart).
internal sealed unsafe partial class ViewPass
{
    // The casters' slope-scaled depth bias, in their largest depth slope per texel: away from the sun, as reversed-Z
    // puts the sun's side at 1. Floating-point depth makes a constant bias depend on depth's magnitude (the Vulkan
    // spec's depth bias for float formats), so the constant part is the receivers' (shadows.slang).
    private const float CasterSlopeBias = -1.5f;

    private readonly SunShadows _sun = new();

    // The first cascade whose casters draw their ready Impostor instead of a mesh level.
    private const int ImpostorCascade = 2;

    // What each MeshInstance last cast, by index: a stamp of its placement and mesh, and its bounding sphere in the
    // cascades' frame (radius 0: nothing). Every cascade leaves out what its sphere keeps outside (MayCast).
    private long[] _instanceStamps = [];
    private (double3 Centre, double Radius)[] _instanceSpheres = [];
    private int _stampedInstances;

    // Whether each was drawn as a mover then: into the map that is read, and never into a Still Map.
    private bool[] _instanceMoves = [];

    // Per mesh row, what it casts as (RowSignature) last Frame, and whether that changed this Frame.
    private long[] _rowSignatures = [];
    private bool[] _rowChanged = [];

    // The most this Frame's wind moves a vertex of any mesh at scale 1, metres: what a swaying cascade's casters reach
    // past the bounds above, which hold them at rest.
    private double _mostSway;

    // Per drawn cascade this Frame, then per MeshInstance and group: whether it may cast into what the cascade draws
    // (MayCast). Decided once, in Prepare, so that the cull reads no transform that was not written.
    private bool[] _mayCast = [];

    // Per drawn cascade this Frame: its run of the extended slice table.
    private readonly int2[] _cascadeSlices = new int2[CasterViews];

    // The maps' image generation the cached cascades were drawn into, and whether the stamps above are current: they
    // are not kept while no cascade is cached.
    private int _mapsGeneration = -1;
    private bool _stampsCurrent;

    // Per frame slot, the passes each drawn cascade made, which ReadDrawStats multiplies its counts by.
    private readonly int[] _slotPasses = new int[CasterViews * Swapchain.FramesInFlight];

    private readonly int[] _cascadeOf = new int[CascadeViews];
    private readonly CasterPart[] _partOf = new CasterPart[CascadeViews];

    // Per vertex kind, solid then cut-out: kind * 2 + masked.
    private readonly VkPipeline[] _casterPipelines = new VkPipeline[4];
    private VkPipeline _impostorCaster;
    private VkPipeline _impostorPlainCaster;
    private readonly ShadowMaps _shadowMaps = null!;
    private readonly StillMaps _stillMaps = null!;
    private ShadowConstants[] _receivers = [];
    private int _preparedCascades;
    private int _culledCascades;

    // For tests: the cascades on the CPU and the maps on the GPU, and settings that replace the Shadow Quality's, so the
    // software renderer can draw cached cascades.
    internal SunShadows Sun => _sun;

    internal ShadowSettings? ShadowOverride { get; set; }

    internal ShadowMaps ShadowMaps => _shadowMaps;

    internal StillMaps StillMaps => _stillMaps;

    // For tests: whether cascades may be split at all.
    internal bool SplitsShadows { get; set; } = true;

    public static void RecordShadows(in PassContext pass) => ((ViewPass)pass.State!).RecordShadowsInto(pass);

    // The casters' pipelines, from the first preset's modules: what a caster draws does not depend on the preset.
    private void CreateCasters(VkPipelineCache cache)
    {
        for (var i = 0; i < _casterPipelines.Length; i++)
        {
            var masked = (i & 1) != 0;
            _casterPipelines[i] = CreateCasterPipeline(
                cache, _modules[0], _layout, (VertexKind)(i / 2), masked ? "shadowVertexMasked\0"u8 : "meshVertex\0"u8, masked ? "shadowFragmentMasked\0"u8 : default,
                SpirvInterface.InputLocations(_meshSpirv.Span, masked ? "shadowVertexMasked" : "meshVertex"));
        }

        _impostorCaster = CreateCasterPipeline(cache, _impostorModules[0], _impostorLayout, null, "impostorCasterVertex\0"u8, "impostorShadowFragment\0"u8, inputs: 1);
        _impostorPlainCaster = CreateCasterPipeline(
            cache, _impostorModules[0], _impostorLayout, null, "impostorPlainCasterVertex\0"u8, "impostorPlainShadowFragment\0"u8, inputs: 1);
    }

    private void DisposeShadows()
    {
        ref var table = ref _device.PInvoke;
        foreach (var pipeline in _casterPipelines)
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, pipeline, null);
        }

        table.vkDestroyPipeline.Invoke(_device.Handle, _impostorCaster, null);
        table.vkDestroyPipeline.Invoke(_device.Handle, _impostorPlainCaster, null);
        _shadowMaps?.Dispose();
        _stillMaps?.Dispose();
        _localMaps?.Dispose();
    }

    // A receiver's two sets: the material table's and the maps'.
    [HotPath]
    private void BindReceiverSets(VkCommandBuffer commands, VkPipelineLayout layout, int slot)
    {
        var sets = stackalloc VkDescriptorSet[2];
        sets[0] = _materials.Set(slot);
        sets[1] = _shadowMaps.Set(slot);
        _device.PInvoke.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, layout, 0, 2, sets, 0, null);
    }

    // In Prepare, after the Views' transforms and the terrain's selection: this Frame's cascades from the first View,
    // each one's group transforms after the Views', and what each View's receivers read.
    [HotPath]
    private void PrepareShadows(int2 target, int groupCount)
    {
        (_preparedCascades, _preparedFaces) = (0, 0);
        var settings = ShadowOverride ?? ShadowSettings.Of(_content.Shadows, _gpu.Info.Kind == DeviceKind.Cpu);
        _shadowMaps.Update(settings.Size, settings.Cascades);

        // A new image holds none of what the cached cascades drew.
        if (_shadowMaps.Generation != _mapsGeneration)
        {
            _mapsGeneration = _shadowMaps.Generation;
            _sun.RedrawCached();
        }

        _stillMaps.Update(_shadowMaps, settings.FirstCached, SplitsShadows && _sun.HasMovers);

        var views = _content.Views;
        if (views.Count == 0)
        {
            return;
        }

        // With neither the sun nor the moon up, what would cast is black: the Frame draws no cascade and its receivers read
        // none. The maps stay, so the light that rises again only draws them anew, one a Frame, while it is still too dim to tell.
        if (_content.Atmosphere is { } sky && sky.Lights(0).CasterColor == default)
        {
            settings = settings with { Cascades = 0 };
        }

        var first = views[0];
        var (_, size) = first.Area.Pixels(target);
        var aspect = size.X > 0 && size.Y > 0 ? size.X / (double)size.Y : 1;
        var camera = new CameraView(first.Camera, aspect);
        var tanY = Math.Tan(first.Camera.VerticalFieldOfView * 0.5);
        // The light that casts: the sun, or the moon when the Atmosphere finds it the stronger. The snap grid stays
        // anchored at the DirectionalLight's frame either way.
        var light = _content.Light;
        var toCamera = _content.ToCamera(light.Frame == default ? camera.Frame : light.Frame, camera.Frame);
        var caster = _content.Atmosphere is { } atmosphere ? atmosphere.Lights(0).Caster : toCamera.ApplyDirection(light.Direction);
        ChooseLocalShadows(camera);
        _content.Terrain?.RedrawMovingShadows(_sun);
        _sun.Prepare(settings, camera, tanY * aspect, tanY, caster, toCamera.Apply(default));
        if (settings.Cascades > settings.FirstCached || _localShadows.Any)
        {
            InvalidateCasters(camera.Frame);
            _content.Terrain?.InvalidateShadows(_sun);
        }
        else
        {
            // No cached cascade and no light that casts: nothing to keep current, and whatever comes back redraws whole.
            _stampsCurrent = false;
            _content.DepartedShadows.Clear();
        }

        _sun.Finish();

        var drawn = _sun.Drawn;
        for (var k = 0; k < drawn.Length; k++)
        {
            (_cascadeOf[k], _partOf[k]) = (drawn[k], _sun.IsSplit(drawn[k]) ? CasterPart.Still : CasterPart.All);
            WriteCasterViews(k, (views.Count + k) * groupCount, groupCount);
        }

        _preparedCascades = drawn.Length;
        foreach (var cascade in _sun.Overlaid)
        {
            var k = _preparedCascades++;
            (_cascadeOf[k], _partOf[k]) = (cascade, CasterPart.Moving);
            WriteCasterViews(k, (views.Count + k) * groupCount, groupCount);
        }

        PrepareLocalFaces(target, groupCount);
        _content.Terrain?.PrepareShadows(_sun, drawn);
        for (var v = 0; v < views.Count; v++)
        {
            var view = new CameraView(views[v].Camera, 1);
            _receivers[v] = _sun.Settings.Cascades == 0 ? default : _sun.Receiver(view, _content.ToCamera(view.Frame, _sun.Frame));
        }
    }

    // The transforms the k-th cascade drawn this Frame culls and draws with, from first on: only of the MeshInstances and
    // groups of its part that may cast into what it draws. All 2,600 of the sample's forest took 0.3 ms a cascade.
    [HotPath]
    private void WriteCasterViews(int k, int first, int groupCount)
    {
        var (cascade, part) = (_cascadeOf[k], _partOf[k]);
        var camera = _sun.ViewOf(cascade);
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        var may = _mayCast.AsSpan(k * groupCount, groupCount);
        for (var i = 0; i < meshes.Count; i++)
        {
            may[i] = !_stampsCurrent
                || ((part == CasterPart.All || _instanceMoves[i] == (part == CasterPart.Moving)) && MayCast(cascade, _instanceSpheres[i], Math.Abs(meshes[i].Scale), part));
            if (may[i])
            {
                _groupViews[first + i] = ViewOf(camera, meshes[i]);
            }
        }

        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            var index = meshes.Count + g;
            may[index] = !group.Scatter && part != CasterPart.Moving && (!_stampsCurrent || MayCast(cascade, (group.ShadowCentre, group.ShadowRadius), group.MostScale));
            if (may[index])
            {
                _groupViews[first + index] = ViewOf(camera, group);
            }
        }
    }

    // Whether a MeshInstance or group, by the sphere InvalidateCasters keeps for it at rest, may cast into what a cascade
    // draws this Frame. The test runs across the light and along it, as the cull's does, so a caster outside whose shadow
    // falls inside is over the box too, however low the sun. A cached cascade draws its rects, casters at rest. One drawn
    // whole every Frame sways: the sphere grows by the wind. One without a sphere counts there, as a group whose upload
    // ends in this Frame's cull pass, after Prepare, casts at once.
    [HotPath]
    private bool MayCast(int cascade, (double3 Centre, double Radius) sphere, double scale, CasterPart part = CasterPart.All) => _sun.Cached(cascade)
        ? sphere.Radius > 0 && _sun.Touches(cascade, sphere.Centre, sphere.Radius, moving: part == CasterPart.Moving)
        : !(sphere.Radius > 0) || _sun.Holds(cascade, sphere.Centre, sphere.Radius + (_mostSway * scale));

    // What changed under the cached cascades since last Frame, each change made dirty where it cast before and where it
    // casts now (SunShadows.Invalidate): a MeshInstance's placement, rotation, scale or mesh; a CPU Scatter group's
    // placement, its upload, its arrival's shadow swap, its rows' change or its removal; a mesh row's residency, Impostor,
    // Caster Level, Stand-in target or arrival phase, through every MeshInstance and group drawing it. The GPU Scatter's
    // groups cast nothing (cull.slang's shadow modes skip them). SunShadows' rolling refresh catches what this misses, but
    // not a wrong sphere: MayCast leaves its caster out of every cascade until the sphere is right.
    // A MeshInstance that moves dirties the map that is read alone where its cascade is split, and leaves the Still Map when it
    // starts to move, or enters it once it has rested. Everything else named above dirties the Still Map, which carries over.
    [HotPath]
    private void InvalidateCasters(FrameId frame)
    {
        // The mesh rows first: a row that casts differently dirties everything that draws it.
        var rows = _meshes.Rows;

        // Stamps left from before the cascades were cached again: every MeshInstance and group stamps afresh.
        if (!_stampsCurrent)
        {
            _stampedInstances = 0;
            foreach (var group in _content.Groups)
            {
                group.ShadowStamp = 0;
            }

            _stampsCurrent = true;
        }

        if (_rowSignatures.Length < rows.Count)
        {
            Array.Resize(ref _rowSignatures, Math.Max(rows.Count * 2, 16));
            Array.Resize(ref _rowChanged, _rowSignatures.Length);
        }

        var (strength, gusts) = (_content.Wind.Strength, _content.Wind.GustShare);
        _mostSway = 0;
        for (var r = 0; r < rows.Count; r++)
        {
            var signature = RowSignature(rows[r]);
            _rowChanged[r] = signature != _rowSignatures[r];
            _rowSignatures[r] = signature;
            _mostSway = rows[r] is { } mesh ? Math.Max(_mostSway, WindRow(mesh, strength, gusts).Z) : _mostSway;
        }

        var departed = _content.DepartedShadows;
        for (var d = 0; d < departed.Count; d++)
        {
            Invalidate(departed[d]);
        }

        departed.Clear();

        var meshes = _content.Meshes;
        if (_instanceStamps.Length < meshes.Count)
        {
            Array.Resize(ref _instanceStamps, Math.Max(meshes.Count * 2, 16));
            Array.Resize(ref _instanceSpheres, _instanceStamps.Length);
            Array.Resize(ref _instanceMoves, _instanceStamps.Length);
        }

        _sun.Split(SplitsShadows && _stillMaps.Ready);
        for (var i = 0; i < _stampedInstances && _sun.Copied >= 0; i++)
        {
            if (_instanceMoves[i] && _instanceSpheres[i].Radius > 0)
            {
                _sun.TakeOut(_instanceSpheres[i].Centre, _instanceSpheres[i].Radius);
            }
        }

        for (var i = 0; i < meshes.Count; i++)
        {
            var instance = meshes[i];
            var position = instance.Position;
            var toFrame = _content.ToCamera(position.Frame, frame);
            var row = instance.Written.MeshRow;
            var place = Mix(Mix(1, toFrame, position.Offset), new double3(instance.Rotation.X, instance.Rotation.Y, instance.Rotation.Z));
            place = Mix(Mix(place, BitConverter.DoubleToInt64Bits(instance.Rotation.W)), BitConverter.DoubleToInt64Bits(instance.Scale));
            var stamp = Mix(place, row);
            var moves = Moves(instance, place, posed: instance.Shape is not null && _rowChanged[row]);
            var sphere = SphereOf(rows[row], toFrame.Apply(position.Offset), Math.Abs(instance.Scale));

            // The sphere too: a mesh made in the Frame another was disposed may take over its row, which then looks unchanged.
            if (i < _stampedInstances && stamp == _instanceStamps[i] && !_rowChanged[row] && sphere == _instanceSpheres[i])
            {
                if (moves != _instanceMoves[i])
                {
                    _instanceMoves[i] = moves;
                    _sun.ChangeSides(sphere.Centre, sphere.Radius);
                }

                continue;
            }

            if (i < _stampedInstances)
            {
                Invalidate(_instanceSpheres[i], _instanceMoves[i]);
            }

            Invalidate(sphere, moves);
            _instanceStamps[i] = stamp;
            _instanceSpheres[i] = sphere;
            _instanceMoves[i] = moves;
        }

        // MeshInstances gone from the end of the list.
        for (var i = meshes.Count; i < _stampedInstances; i++)
        {
            Invalidate(_instanceSpheres[i], _instanceMoves[i]);
        }

        _stampedInstances = meshes.Count;

        var groups = _content.Groups;
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            if (group.Scatter)
            {
                continue;
            }

            // A group casts once uploaded, from its arrival's shadow swap on (cull.slang).
            var casts = group.Uploaded && (group.Arrival == 0 || group.Arrival >= InstanceCull.ArrivalShadowSwap);
            var origin = group.Origin;
            var toFrame = _content.ToCamera(origin.Frame, frame);
            var stamp = Mix(Mix(casts ? group.Count : -1, toFrame, origin.Offset), group.RowCount);
            var changedRow = false;
            var meshRadius = 0.0;
            foreach (var row in group.MeshRows)
            {
                changedRow |= _rowChanged[row];
                meshRadius = Math.Max(meshRadius, ReachOf(rows[row]));
            }

            if (stamp == group.ShadowStamp && !changedRow)
            {
                continue;
            }

            var bounds = group.BoundsCentre;
            var sphere = casts
                ? (toFrame.Apply(origin.Offset + new double3(bounds.X, bounds.Y, bounds.Z)), group.BoundsRadius + (meshRadius * group.MostScale))
                : default;
            Invalidate((group.ShadowCentre, group.ShadowRadius));
            Invalidate(sphere);
            group.ShadowStamp = stamp;
            (group.ShadowCentre, group.ShadowRadius) = sphere;
        }
    }

    // Whether a MeshInstance moves, as opposed to standing still: its place or its pose changed twice within RestFrames, and
    // has gone on changing since. So whatever is only put somewhere, once, stands still, as does a mesh that arrives. It is
    // the instance's own, as an index passes to another when one is removed.
    [HotPath]
    private bool Moves(MeshInstance instance, long place, bool posed)
    {
        var recent = _frame - instance.CastChanged <= SunShadows.RestFrames;
        if (place != instance.CastPlace || posed)
        {
            instance.CastMoves = recent;
            instance.CastChanged = instance.CastPlace == 0 ? instance.CastChanged : _frame;
            instance.CastPlace = place;
        }
        else
        {
            instance.CastMoves &= recent;
        }

        return instance.CastMoves;
    }

    [HotPath]
    private void Invalidate((double3 Centre, double Radius) sphere, bool moves = false)
    {
        if (sphere.Radius > 0)
        {
            if (moves)
            {
                _sun.InvalidateMoving(sphere.Centre, sphere.Radius);
            }
            else
            {
                _sun.Invalidate(sphere.Centre, sphere.Radius);
            }

            _localShadows.Touch(sphere.Centre, sphere.Radius);
        }
    }

    // A mesh row's bounding sphere at an origin and scale, in the cascades' frame; a proxy's is its target's.
    private (double3 Centre, double Radius) SphereOf(Mesh? row, double3 origin, double scale)
    {
        var reach = ReachOf(row);
        return reach > 0 ? (origin, reach * scale) : default;
    }

    // How far a row's mesh reaches from its origin, at scale 1: its sphere's centre's distance plus its radius. A proxy
    // reaches as far as the farthest of the meshes it may draw; a mesh not yet resident as far as the fallback it draws
    // as meanwhile, too (BuildTables).
    private double ReachOf(Mesh? row)
    {
        if (row is null)
        {
            return 0;
        }

        if (row.IsProxy)
        {
            return Math.Max(Math.Max(ReachOf(row.Target), ReachOf(row.Previous)), Math.Max(ReachOf(row.Own), ReachOf(row.StandIn)));
        }

        var sphere = row.Sphere;
        var reach = Math.Sqrt((sphere.X * sphere.X) + (sphere.Y * sphere.Y) + (sphere.Z * sphere.Z)) + sphere.W;
        if (!row.IsResident && !ReferenceEquals(row, _fallback))
        {
            reach = Math.Max(reach, ReachOf(_fallback));
        }

        return reach;
    }

    // What a mesh row casts as in a cached cascade: a variant slot's target as it casts, which side of its arrival's
    // shadow swap it is on (cull.slang) and the mesh it replaced; or a mesh's residency, Caster Level and Impostor word,
    // which changes when the full atlas replaces the quick one. A group names the slot's row, never its target's, so the
    // slot's signature carries the target's. A bent shape casts anew with each pose, on the spot too.
    [HotPath]
    private long RowSignature(Mesh? row) => row switch
    {
        null => 0,
        { IsProxy: true } proxy => Mix(Mix(Mix(Mix((proxy.Target?.Row ?? -1) * 8L, proxy.Arrival is > 0 and < InstanceCull.ArrivalShadowSwap ? 3 : 5), RowSignature(proxy.Target)),
            proxy.Previous?.Row ?? -1), RowSignature(proxy.Previous)),
        { Shape: { } shape } mesh => Mix(mesh.IsResident ? 1 : 2, shape.Stamp),
        { } mesh => (mesh.IsResident ? 1 : 2) + (mesh.HasCaster ? 4 : 0) + ((long)ImpostorWord(mesh) << 3),
    };

    // A placement: the point and the turn of the frame's axes, as the cascades' frame sees them.
    internal static long Mix(long stamp, in FrameTransform toFrame, double3 offset)
    {
        stamp = Mix(stamp, toFrame.Apply(offset));
        stamp = Mix(stamp, toFrame.ApplyDirection(double3.UnitX));
        return Mix(stamp, toFrame.ApplyDirection(double3.UnitY));
    }

    private static long Mix(long stamp, double3 value) =>
        Mix(Mix(Mix(stamp, BitConverter.DoubleToInt64Bits(value.X)), BitConverter.DoubleToInt64Bits(value.Y)), BitConverter.DoubleToInt64Bits(value.Z));

    // The shift carries the top bit down: a product by an odd number keeps a change there alone where it is, so the signs
    // of two negated coordinates would cancel, and a point and its mirror image would stamp alike.
    private static long Mix(long stamp, long value)
    {
        stamp = (stamp * 1_000_003) ^ value;
        return stamp ^ (stamp >>> 29);
    }

    // After the tables are built, in the cull pass: each drawn cascade's slices, the MeshInstances' and groups' that may
    // cast into what it draws, copied after the base table from `from`; returns the table's new end.
    [HotPath]
    private int PrepareCascadeSlices(int from)
    {
        var end = from;
        for (var k = 0; k < PreparedCasters; k++)
        {
            var may = _mayCast.AsSpan(k * _preparedGroups, _preparedGroups);
            var first = end;
            for (var slice = 0; slice < _scatterSlice; slice++)
            {
                if (may[(int)_slices[slice].Group])
                {
                    _slices[end++] = _slices[slice];
                }
            }

            _cascadeSlices[k] = new int2(first, end);
        }

        return end;
    }

    // The cull pass's part, after the Views' early cull: each cascade drawn this Frame culled in the shadow mode, the
    // slices of the groups that may cast into it. The pyramid's set stays bound from the early cull.
    [HotPath]
    private void DispatchCascades(VkCommandBuffer commands, int slot)
    {
        if (_culledCascades == 0 || _scatterSlice == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var bound = -1;
        for (var k = 0; k < _culledCascades; k++)
        {
            var (first, end) = (_cascadeSlices[k].X, _cascadeSlices[k].Y);
            if (end == first)
            {
                continue;
            }

            var mode = _sun.Cached(_cascadeOf[k]) ? (int)CullMode.Cached : (int)CullMode.Shadow;
            if (mode != bound)
            {
                bound = mode;
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[mode]);
            }

            var push = CascadePushFor(_rings[slot].Address, _works[slot].Address, _culledViews + k, k, first, end);
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _cullLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CullPush), &push);
            var slices = end - first;
            table.vkCmdDispatch.Invoke(commands, Math.Min(slices, SliceRow), (slices + SliceRow - 1) / SliceRow, 1);
        }
    }

    // cull.slang's shadow or cached mode for the k-th cascade drawn: its box, its casters' Detail Level, whether
    // Impostors cast in it, its slices and, cached, its dirty rects. Only the nearest cascade may ask for a finer level
    // than the last; cascades from the third on cast Impostors, as a far cascade's footprint holds tens of thousands of
    // trees (M3 slice 23).
    private CullPush CascadePushFor(ulong ring, ulong work, int cullView, int k, int firstSlice, int endSlice)
    {
        var cascade = _cascadeOf[k];
        var start = work + (ulong)(cullView * _workLayout.Stride);
        var settings = _sun.Settings;
        ref readonly var c = ref _sun[cascade];
        var extent = (float)c.Extent(settings.Size);
        var level = cascade == 0 ? settings.NearLevel : ShadowSettings.LastLevel;
        var impostors = cascade >= ImpostorCascade ? 1u << 8 : 0u;
        var cached = _sun.Cached(cascade);
        return new CullPush
        {
            Instances = _pool.Address,
            Meshes = ring + (ulong)_ringLayout.Rows,
            Groups = ring + (ulong)_ringLayout.Groups + (ulong)(cullView * _preparedGroups * sizeof(GroupView)),
            Slices = ring + (ulong)_ringLayout.Slices,
            Commands = start,
            Visible = start + (ulong)_workLayout.Visible,
            Faded = start + (ulong)_workLayout.Faded,
            View = ring + (ulong)(cullView * sizeof(ViewConstants)),
            Visibility = cached ? ring + (ulong)_ringLayout.CasterRects + (ulong)(k * CascadeRects * sizeof(float4)) : _visibility.Address,
            Area = cached ? new int2(_cascadeRectCount[k], 0) : default,
            SliceCount = (uint)endSlice,
            FirstSlice = (uint)firstSlice,
            Levels = (uint)level | impostors,
            Planes = new float4(extent, extent + (float)c.Slack, extent + (float)SunShadows.Toward, 0),
        };
    }

    // The most rects a cached cascade's cull reads: its own, or one for its whole box.
    internal const int CascadeRects = SunShadows.MaxRects;

    // Per drawn cascade this Frame, how many rects WriteCascadeRects wrote.
    private readonly int[] _cascadeRectCount = new int[CascadeViews];

    // Each drawn cached cascade's dirty rects in its light axes, metres from its centre, as castCached reads them: the
    // whole box when it redraws whole.
    [HotPath]
    private void WriteCascadeRects(byte* rects)
    {
        var size = _sun.Settings.Size;
        for (var k = 0; k < _preparedCascades; k++)
        {
            var cascade = _cascadeOf[k];
            _cascadeRectCount[k] = 0;
            if (!_sun.Cached(cascade))
            {
                continue;
            }

            var target = new Span<float4>(rects + (k * CascadeRects * sizeof(float4)), CascadeRects);
            var moving = _partOf[k] == CasterPart.Moving;
            if (!moving && _sun.Update(cascade).Full)
            {
                target[0] = _sun.MetreRect(cascade, _sun[cascade].Box(size));
                _cascadeRectCount[k] = 1;
                continue;
            }

            var dirty = moving ? _sun.OverlaidRects(cascade) : _sun.Rects(cascade);
            for (var r = 0; r < dirty.Length; r++)
            {
                target[r] = _sun.MetreRect(cascade, dirty[r]);
            }

            _cascadeRectCount[k] = dirty.Length;
        }
    }

    // A cascade's constants in the ring: its light axes as rows, orthographic, and the first View's camera's offset
    // from its centre, for the terrain.
    [HotPath]
    private ViewConstants CascadeConstants(int cascade)
    {
        var camera = _sun.ViewOf(cascade);
        var first = new CameraView(_content.Views[0].Camera, 1);
        var offset = first.Origin - _sun[cascade].Centre;
        return new ViewConstants
        {
            View0 = new float4(camera.ViewRow0, 0),
            View1 = new float4(camera.ViewRow1, 0),
            View2 = new float4(camera.ViewRow2, 0),
            Projection = camera.Projection,
            Depth = _sun.DepthRow(cascade),
            Origin = new float4((float)offset.X, (float)offset.Y, (float)offset.Z, 0),

            // A cascade drawn every Frame sways with the Views; the cached ones keep the rest pose, so the wind never
            // redraws them, and their receivers undo their own sway (shadows.slang's sunLight, docs/design/foliage.md).
            Wind = _sun.Cached(cascade) ? default : WindIn(camera.Frame),
            WindTime = _windTime,
        };
    }

    // The shadows pass: each cascade culled this Frame drawn into its layer, then every layer back to the receivers.
    // Cascade 0 and a cached cascade redrawn whole clear their layer and draw once; a cached cascade otherwise keeps its
    // layer, clears its dirty rects' pieces and draws their casters once per wrap quadrant a piece lies in, scissored
    // to that quadrant's pieces. A split cascade does that in its Still Map; then, in the map that is read, the Still Map's
    // texels take the place of the clear, and only what moves is drawn.
    [HotPath]
    private void RecordShadowsInto(in PassContext pass)
    {
        RecordLocalFaces(pass);
        var commands = pass.Commands;
        var maps = _shadowMaps;
        var copied = _culledViews > 0 ? _sun.Copied : -1;
        if (_culledCascades == 0 && copied < 0)
        {
            if (maps.Fresh)
            {
                maps.ToReading(commands);
            }

            return;
        }

        ref var table = ref _device.PInvoke;
        var size = maps.Size;

        // Before anything draws into either: the map that is read still holds the last Frame.
        if (copied >= 0)
        {
            _stillMaps.ToDrawing(commands);
            _stillMaps.Copy(commands, copied, size);
        }

        maps.ToDrawing(commands);
        Span<int4> pieces = stackalloc int4[(SunShadows.MaxRects + 1) * 4];
        Span<int> quadrants = stackalloc int[pieces.Length];
        var clears = stackalloc VkClearRect[pieces.Length];
        for (var k = 0; k < _culledCascades; k++)
        {
            var cullView = _culledViews + k;
            var (cascade, part) = (_cascadeOf[k], _partOf[k]);
            var moving = part == CasterPart.Moving;
            var whole = !moving && (!_sun.Cached(cascade) || _sun.Update(cascade).Full);
            if (part == CasterPart.Still)
            {
                _stillMaps.ToDrawing(commands);
            }
            else if (moving)
            {
                _stillMaps.ToReading(commands);
            }

            var depth = new VkRenderingAttachmentInfo
            {
                ImageView = part == CasterPart.Still ? _stillMaps.Layer(cascade) : maps.Layer(cascade),
                ImageLayout = VkImageLayout.DepthAttachmentOptimal,
                LoadOp = whole ? VkAttachmentLoadOp.Clear : VkAttachmentLoadOp.Load,
                StoreOp = VkAttachmentStoreOp.Store,
            };
            depth.ClearValue.DepthStencil.Depth = 0f;
            var rendering = new VkRenderingInfo { RenderArea = new VkRect2D { Extent = new VkExtent2D(size, size) }, LayerCount = 1, DepthAttachment = &depth };
            table.vkCmdBeginRendering.Invoke(commands, &rendering);
            var count = 0;
            if (!whole)
            {
                foreach (var rect in moving ? _sun.OverlaidRects(cascade) : _sun.Rects(cascade))
                {
                    count += _sun.Pieces(cascade, rect, pieces[count..], quadrants[count..]);
                }
            }

            if (moving)
            {
                _stillMaps.DrawOver(commands, cascade, size, pieces[..count]);
            }
            else if (!whole)
            {
                for (var p = 0; p < count; p++)
                {
                    var piece = pieces[p];
                    clears[p] = new VkClearRect { Rect = new VkRect2D { Offset = new VkOffset2D(piece.X, piece.Y), Extent = new VkExtent2D(piece.Z, piece.W) }, LayerCount = 1 };
                }

                var clear = new VkClearAttachment { AspectMask = VkImageAspectFlags.DepthBit };
                clear.ClearValue.DepthStencil.Depth = 0f;
                table.vkCmdClearAttachments.Invoke(commands, 1, &clear, count, clears);
            }

            // Of what only stands still or was only uncovered, the Still Map's texels are all.
            var draws = _commandCount > 0 && _cascadeSlices[k].Y > _cascadeSlices[k].X;
            table.vkCmdSetDepthBias.Invoke(commands, 0, 0, CasterSlopeBias);
            var passes = 0;
            ref readonly var c = ref _sun[cascade];
            for (var quadrant = 0; quadrant < 4; quadrant++)
            {
                // Its scissor: the whole layer, or the bounds of the quadrant's pieces.
                var (x0, y0, x1, y1) = whole ? (0, 0, size, size) : (int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);
                if (!whole)
                {
                    for (var p = 0; p < count; p++)
                    {
                        if (quadrants[p] == quadrant)
                        {
                            var piece = pieces[p];
                            (x0, y0, x1, y1) = (Math.Min(x0, piece.X), Math.Min(y0, piece.Y), Math.Max(x1, piece.X + piece.Z), Math.Max(y1, piece.Y + piece.W));
                        }
                    }
                }
                else if (quadrant > 0)
                {
                    break;
                }

                if (x1 <= x0)
                {
                    continue;
                }

                // The box drawn where its columns and rows land in the layer: before the wrap from the offset on, past it
                // a layer's side earlier. Cascade 0 and a whole redraw have offset 0.
                var (ox, oy) = _sun.Cached(cascade) ? (c.OffsetX(size), c.OffsetY(size)) : (0, 0);
                var viewport = new VkViewport
                {
                    X = ox - ((quadrant & 1) * size), Y = oy - ((quadrant >> 1) * size), Width = size, Height = size, MinDepth = 0, MaxDepth = 1,
                };
                var scissor = new VkRect2D { Offset = new VkOffset2D(x0, y0), Extent = new VkExtent2D(x1 - x0, y1 - y0) };
                table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
                table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
                if (draws)
                {
                    DrawCasters(commands, pass.Slot, cullView);
                }

                if (!moving)
                {
                    _content.Terrain?.DrawShadow(commands, pass.Slot, ViewAddress(pass.Slot, cullView), k);
                }

                passes++;
            }

            _slotPasses[(pass.Slot * CasterViews) + k] = passes;
            table.vkCmdEndRendering.Invoke(commands);
        }

        maps.ToReading(commands);
        if (copied >= 0)
        {
            _stillMaps.ToReading(commands);
        }

        _sun.Recorded();
    }

    // One cascade's instances: solid buckets with no fragment shader, cut-outs with their coverage, both sides of
    // every face, then its Impostors.
    [HotPath]
    private void DrawCasters(VkCommandBuffer commands, int slot, int cullView)
    {
        ref var table = ref _device.PInvoke;
        var set = _materials.Set(slot);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
        var buffer = _meshes.Buffer;
        var zero = default(Brutal.ByteSize64);
        table.vkCmdBindVertexBuffers.Invoke(commands, 0, 1, &buffer, &zero);
        table.vkCmdBindIndexBuffer.Invoke(commands, buffer, zero, VkIndexType.UInt32);
        var draw = DrawPushFor(slot, cullView);
        var (work, compact, count, materials) = IndirectFor(slot, cullView, CullMode.Early);
        var bound = -1;
        for (var b = 0; b < MeshBuckets; b++)
        {
            // bucket = kind * 6 + shading * 2 + doubleSided; nothing fades in a cascade.
            var shading = (MeshShading)(b / 2 % 3);
            if (_bucketCommands[b] == 0 || shading == MeshShading.Faded)
            {
                continue;
            }

            var pipeline = (ShadedAs(b) * 2) + (shading == MeshShading.Masked ? 1 : 0);
            if (pipeline != bound)
            {
                bound = pipeline;
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _casterPipelines[pipeline]);
            }

            DrawBucket(commands, draw, b, work, compact, count, materials);
        }

        var cards = _bucketCommands[ImpostorBucket];
        if (cards == 0)
        {
            return;
        }

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _sun.Settings.PlainImpostors ? _impostorPlainCaster : _impostorCaster);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _impostorLayout, 0, 1, &set, 0, null);
        var start = _bucketStarts[ImpostorBucket];
        var push = draw with { DrawMaterials = materials + (start * sizeof(uint)) };
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _impostorLayout, Stages, 0, sizeof(DrawPush), &push);
        table.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, work, (Brutal.ByteSize64)(compact + (start * sizeof(DrawCommand))), work,
            (Brutal.ByteSize64)(count + (ImpostorBucket * sizeof(uint))), (int)cards, sizeof(DrawCommand));
    }

    // A caster's pipeline: depth only into a cascade's layer, reversed-Z, both sides of every face, with the slope
    // bias dynamic. A solid caster has no fragment shader, so the GPU keeps its early depth test. kind is the vertex
    // kind's specialisation constant, null for the card; the vertex input is PackedVertex's attributes at the locations
    // whose bits inputs sets, which its vertex entry point reads.
    private VkPipeline CreateCasterPipeline(
        VkPipelineCache cache, VkShaderModule module, VkPipelineLayout layout, VertexKind? kind, ReadOnlySpan<byte> vertexName, ReadOnlySpan<byte> fragmentName, uint inputs)
    {
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var kindValue = (uint)(kind ?? VertexKind.Static);
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &kindValue };
            var special = kind is null ? null : &specialization;
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = module, Name = vertex, SpecializationInfo = special };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = module, Name = fragment, SpecializationInfo = special };
            var binding = new VkVertexInputBindingDescription { Binding = 0, Stride = (Brutal.ByteSize32)PackedVertex.Bytes, InputRate = VkVertexInputRate.Vertex };
            var attribute = stackalloc VkVertexInputAttributeDescription[5];
            var attributes = 0;
            for (var location = 0; location < 5; location++)
            {
                if ((inputs & (1u << location)) != 0)
                {
                    attribute[attributes++] = Attribute(location);
                }
            }

            var vertexInput = new VkPipelineVertexInputStateCreateInfo
            {
                VertexBindingDescriptionCount = 1,
                VertexBindingDescriptions = &binding,
                VertexAttributeDescriptionCount = attributes,
                VertexAttributeDescriptions = attribute,
            };
            return CreateDepthOnlyPipeline(_gpu, cache, layout, stages, fragmentName.IsEmpty ? 1 : 2, &vertexInput);
        }
    }

    // The fixed state every depth-only caster shares, terrain's too (TerrainDraw.DrawShadow). Where the device clamps
    // depth, a caster nearer the sun than the cascade's Toward reach still casts, flattened onto its near plane;
    // elsewhere it is clipped.
    internal static VkPipeline CreateDepthOnlyPipeline(
        GpuDevice gpu, VkPipelineCache cache, VkPipelineLayout layout, VkPipelineShaderStageCreateInfo* stages, int stageCount, VkPipelineVertexInputStateCreateInfo* vertexInput,
        VkCompareOp compare = VkCompareOp.Greater)
    {
        var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
        var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
        var raster = new VkPipelineRasterizationStateCreateInfo
        {
            PolygonMode = VkPolygonMode.Fill,
            CullMode = VkCullModeFlags.None,
            FrontFace = VkFrontFace.CounterClockwise,
            DepthClampEnable = (gpu.EnabledFeatures & DeviceFeatures.DepthClamp) != 0,
            DepthBiasEnable = true,
            LineWidth = 1,
        };
        var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
        var depthState = new VkPipelineDepthStencilStateCreateInfo { DepthTestEnable = true, DepthWriteEnable = true, DepthCompareOp = compare };
        var blend = new VkPipelineColorBlendStateCreateInfo();
        var dynamicStates = stackalloc VkDynamicState[3];
        dynamicStates[0] = VkDynamicState.Viewport;
        dynamicStates[1] = VkDynamicState.Scissor;
        dynamicStates[2] = VkDynamicState.DepthBias;
        var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 3, DynamicStates = dynamicStates };
        var rendering = new VkPipelineRenderingCreateInfo { DepthAttachmentFormat = ShadowMaps.Format };
        var info = new VkGraphicsPipelineCreateInfo
        {
            Next = &rendering,
            StageCount = stageCount,
            Stages = stages,
            VertexInputState = vertexInput,
            InputAssemblyState = &assembly,
            ViewportState = &viewport,
            RasterizationState = &raster,
            MultisampleState = &multisample,
            DepthStencilState = &depthState,
            ColorBlendState = &blend,
            DynamicState = &dynamic,
            Layout = layout,
        };
        VkPipeline pipeline;
        var device = gpu.Device;
        GpuDevice.Check(device.PInvoke.vkCreateGraphicsPipelines.Invoke(device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
        return pipeline;
    }
}
