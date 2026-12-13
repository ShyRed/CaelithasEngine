using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Brutal.MeshOptimizer;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Gltf;

/// <summary>
/// Cooks a glTF model's default scene into one cooked mesh (<see cref="MeshFile"/>): every primitive becomes a submesh
/// with node transforms applied, welded, ordered for the vertex cache and fetch, and split into meshlets.
/// </summary>
/// <remarks>
/// <para>
/// Integer and normalized attributes (<c>KHR_mesh_quantization</c>) are decoded to floats; the GPU format stays full
/// precision until a renderer needs less. Triangle strips and fans become lists. A node with a mirroring transform has
/// its triangles' winding flipped, so front faces stay counter-clockwise. A primitive with no normals gets flat ones,
/// as the spec asks. Skins, morph targets, animations, cameras and lights are not cooked: a static prop is.
/// </para>
/// <para>
/// meshoptimizer's vertex cache and fetch optimisation and its meshlet builder run in a fixed order on fixed input, so
/// the same model gives the same bytes; CI cooks the sample on Linux and compares with the lock written on Windows.
/// </para>
/// </remarks>
internal static class GltfMeshCooker
{
    private const float ConeWeight = 0.25f;

    // The most index uses (corners) one cooked vertex gets: see Builder.SplitSharedVertices.
    private const int MaxValence = 256;

    // The largest coordinate a cooked position may have. Meshlet cones square the cross products of edges in float,
    // so an edge's fourth power must stay under float's 3.4e38: ±1e8 leaves room, and no mesh is that large (big
    // worlds place meshes in Universe frames).
    private const float MaxCoordinate = 1e8f;

    /// <summary>Cooks the model.</summary>
    /// <param name="document">The model, checked by <see cref="GltfDocument.Read"/>.</param>
    /// <param name="imageName">The Asset name the cooked mesh uses for an image, by its index in <c>images</c>.</param>
    /// <param name="maxElements">The most vertices, and the most indices, the scene may have before welding.</param>
    /// <returns>The cooked mesh's bytes.</returns>
    /// <exception cref="InvalidDataException">The model has nothing to draw, a primitive this importer can't cook, or too much geometry.</exception>
    public static byte[] Cook(GltfDocument document, Func<int, AssetName> imageName, int maxElements = MeshFile.MaxElements)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(imageName);
        var mesh = new Builder { MaxElements = Math.Min(maxElements, MeshFile.MaxElements) };
        foreach (var (node, world) in Instances(document))
        {
            var primitives = document.Root.Meshes![document.Root.Nodes![node].Mesh!.Value].Primitives!;
            for (var p = 0; p < primitives.Length; p++)
            {
                AddPrimitive(document, primitives[p], world, $"nodes[{node}] (meshes[{document.Root.Nodes[node].Mesh}].primitives[{p}])", mesh);
            }
        }

        if (mesh.Submeshes.Count == 0)
        {
            throw new InvalidDataException("The model's scene has no triangles to cook.");
        }

        var strings = new List<byte>();
        var textures = Textures(document, imageName, strings);
        var materials = Materials(document);
        var vertices = CollectionsMarshal.AsSpan(mesh.Vertices);
        var (min, max) = Box(vertices);
        return MeshFile.Write(new MeshFileContent(
            vertices,
            CollectionsMarshal.AsSpan(mesh.Indices),
            CollectionsMarshal.AsSpan(mesh.Submeshes),
            CollectionsMarshal.AsSpan(mesh.Meshlets),
            CollectionsMarshal.AsSpan(mesh.MeshletVertices),
            CollectionsMarshal.AsSpan(mesh.MeshletTriangles),
            materials,
            textures,
            CollectionsMarshal.AsSpan(strings),
            min,
            max,
            Sphere(vertices)));
    }

    // Each node with a mesh in the default scene (or, with no scene, under every root), with its world transform, in
    // depth-first order. glTF matrices are column-major with column vectors; System.Numerics uses row vectors, so the
    // same 16 floats in order are the same transform.
    private static List<(int Node, Matrix4x4 World)> Instances(GltfDocument document)
    {
        var nodes = document.Root.Nodes ?? [];
        var roots = document.DefaultScene?.Nodes
            ?? (document.Root.Scenes is { Length: > 0 } ? [] : Enumerable.Range(0, nodes.Length).Where(n => document.Parent(n) < 0).ToArray());
        var instances = new List<(int, Matrix4x4)>();
        var stack = new Stack<(int Node, Matrix4x4 Parent)>();
        for (var i = roots.Length - 1; i >= 0; i--)
        {
            stack.Push((roots[i], Matrix4x4.Identity));
        }

        while (stack.TryPop(out var item))
        {
            var node = nodes[item.Node];
            var world = Local(node) * item.Parent;
            if (node.Mesh is not null)
            {
                instances.Add((item.Node, world));
            }

            var children = node.Children ?? [];
            for (var i = children.Length - 1; i >= 0; i--)
            {
                stack.Push((children[i], world));
            }
        }

        return instances;
    }

    private static Matrix4x4 Local(GltfNode node)
    {
        if (node.Matrix is { } m)
        {
            return new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        }

        var scale = node.Scale is { } s ? new Vector3(s[0], s[1], s[2]) : Vector3.One;
        var rotation = node.Rotation is { } r ? Quaternion.Normalize(new Quaternion(r[0], r[1], r[2], r[3])) : Quaternion.Identity;
        var translation = node.Translation is { } t ? new Vector3(t[0], t[1], t[2]) : Vector3.Zero;
        if (!float.IsFinite(rotation.X))
        {
            rotation = Quaternion.Identity;
        }

        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }

    private static void AddPrimitive(GltfDocument document, GltfPrimitive primitive, Matrix4x4 world, string what, Builder mesh)
    {
        if (primitive.Mode is < 4)
        {
            throw new InvalidDataException($"{what} draws points or lines (mode {primitive.Mode}); only triangles are cooked.");
        }

        var attributes = primitive.Attributes!;
        if (!attributes.TryGetValue("POSITION", out var positionAccessor))
        {
            throw new InvalidDataException($"{what} has no POSITION.");
        }

        // Checked before anything per vertex is allocated: instancing can multiply a small file's geometry.
        var count = document.Count(positionAccessor);
        // A list has as many indices as elements; a strip or fan of n elements makes n - 2 triangles, under 3n indices.
        var indexCount = (primitive.Indices is { } indexAccessor ? (long)document.Count(indexAccessor) : count) * (primitive.Mode == 4 ? 1 : 3);
        if ((mesh.SourceVertices += count) > mesh.MaxElements || (mesh.SourceIndices += indexCount) > mesh.MaxElements)
        {
            throw new InvalidDataException($"The model's scene has more than {mesh.MaxElements} vertices or indices once {what} is added.");
        }

        var source = new MeshFileVertex[count];
        var positions = Read(document, positionAccessor, "POSITION", what, 3);
        var normals = attributes.TryGetValue("NORMAL", out var n) ? Read(document, n, "NORMAL", what, 3) : null;
        var tangents = attributes.TryGetValue("TANGENT", out var t) ? Read(document, t, "TANGENT", what, 4) : null;
        var uv0 = attributes.TryGetValue("TEXCOORD_0", out var u0) ? Read(document, u0, "TEXCOORD", what, 2) : null;
        var uv1 = attributes.TryGetValue("TEXCOORD_1", out var u1) ? Read(document, u1, "TEXCOORD", what, 2) : null;
        float[]? colors = null;
        var colorComponents = 0;
        if (attributes.TryGetValue("COLOR_0", out var c))
        {
            colorComponents = document.Components(c);
            colors = Read(document, c, "COLOR", what, colorComponents);
        }

        Matrix4x4.Invert(world, out var inverse);
        var normalMatrix = Matrix4x4.Transpose(inverse);
        for (var i = 0; i < count; i++)
        {
            var position = Vector3.Transform(new Vector3(positions[3 * i], positions[(3 * i) + 1], positions[(3 * i) + 2]), world);
            var normal = normals is null ? Vector3.Zero : Unit(Vector3.TransformNormal(new Vector3(normals[3 * i], normals[(3 * i) + 1], normals[(3 * i) + 2]), normalMatrix));
            var tangent = tangents is null
                ? Vector4.Zero
                : new Vector4(Unit(Vector3.TransformNormal(new Vector3(tangents[4 * i], tangents[(4 * i) + 1], tangents[(4 * i) + 2]), world)), tangents[(4 * i) + 3] < 0 ? -1 : 1);
            var color = colors is null ? 0xFFFFFFFFu : Color(colors.AsSpan(colorComponents * i, colorComponents));
            source[i] = new MeshFileVertex(
                position,
                normal,
                tangent,
                uv0 is null ? Vector2.Zero : new Vector2(uv0[2 * i], uv0[(2 * i) + 1]),
                uv1 is null ? Vector2.Zero : new Vector2(uv1[2 * i], uv1[(2 * i) + 1]),
                color,
                0);
            if (!(Math.Abs(position.X) <= MaxCoordinate && Math.Abs(position.Y) <= MaxCoordinate && Math.Abs(position.Z) <= MaxCoordinate))
            {
                throw new InvalidDataException($"{what} has a position past ±{MaxCoordinate:0e0} after its node's transform.");
            }
        }

        var indices = Triangles(document, primitive, count, what);
        if (world.GetDeterminant() < 0)
        {
            for (var i = 0; i < indices.Length; i += 3)
            {
                (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
            }
        }

        if (normals is null)
        {
            (source, indices) = FlatNormals(source, indices);
        }

        if (indices.Length == 0)
        {
            return;
        }

        mesh.Add(source, indices, primitive.Material, what);
    }

    private static float[] Read(GltfDocument document, int accessor, string semantic, string what, int components)
    {
        var a = document.Root.Accessors![accessor];
        var quantized = document.IsQuantized;
        var valid = (semantic, a.ComponentType, a.Normalized) switch
        {
            (_, 5126, _) => true,
            ("POSITION", 5120 or 5121 or 5122 or 5123, _) => quantized,
            ("NORMAL" or "TANGENT", 5120 or 5122, true) => quantized,
            ("TEXCOORD", 5121 or 5123, true) => true,
            ("TEXCOORD", 5120 or 5121 or 5122 or 5123, _) => quantized,
            ("COLOR", 5121 or 5123, true) => true,
            _ => false,
        };
        var componentsMatch = semantic == "COLOR" ? a.Type is "VEC3" or "VEC4" : document.Components(accessor) == components && !a.Type!.StartsWith("MAT", StringComparison.Ordinal);
        if (!valid || !componentsMatch)
        {
            throw new InvalidDataException(
                $"{what}'s {semantic} accessor is {a.Type} of component type {a.ComponentType}{(a.Normalized ? ", normalized" : "")}, which glTF{(quantized ? " with KHR_mesh_quantization" : "")} does not allow.");
        }

        var values = new float[a.Count * document.Components(accessor)];
        document.ReadFloats(accessor, values);
        if (!Array.TrueForAll(values, float.IsFinite))
        {
            throw new InvalidDataException($"{what}'s {semantic} holds a value that is not finite.");
        }

        return values;
    }

    private static uint[] Triangles(GltfDocument document, GltfPrimitive primitive, int vertexCount, string what)
    {
        uint[] indices;
        if (primitive.Indices is { } accessor)
        {
            indices = new uint[document.Count(accessor)];
            document.ReadIndices(accessor, indices);
            foreach (var index in indices)
            {
                if (index >= (uint)vertexCount)
                {
                    throw new InvalidDataException($"{what} has index {index}, but only {vertexCount} vertices.");
                }
            }
        }
        else
        {
            indices = new uint[vertexCount];
            for (var i = 0; i < vertexCount; i++)
            {
                indices[i] = (uint)i;
            }
        }

        switch (primitive.Mode)
        {
            case 4:
                return indices.Length % 3 == 0
                    ? indices
                    : throw new InvalidDataException($"{what} has {indices.Length} indices, not a whole number of triangles.");
            case 5: // strip: every other triangle is wound the other way
            {
                var list = new uint[Math.Max(0, indices.Length - 2) * 3];
                for (var i = 0; i + 2 < indices.Length; i++)
                {
                    var odd = i % 2 == 1;
                    list[3 * i] = indices[i];
                    list[(3 * i) + 1] = indices[odd ? i + 2 : i + 1];
                    list[(3 * i) + 2] = indices[odd ? i + 1 : i + 2];
                }

                return list;
            }

            default: // fan, around the first vertex
            {
                var list = new uint[Math.Max(0, indices.Length - 2) * 3];
                for (var i = 0; i + 2 < indices.Length; i++)
                {
                    list[3 * i] = indices[i + 1];
                    list[(3 * i) + 1] = indices[i + 2];
                    list[(3 * i) + 2] = indices[0];
                }

                return list;
            }
        }
    }

    // One vertex per corner, with its face's normal; welding later joins the corners that end up the same.
    private static (MeshFileVertex[] Vertices, uint[] Indices) FlatNormals(MeshFileVertex[] vertices, uint[] indices)
    {
        var flat = new MeshFileVertex[indices.Length];
        var sequence = new uint[indices.Length];
        for (var i = 0; i < indices.Length; i += 3)
        {
            var a = vertices[indices[i]];
            var b = vertices[indices[i + 1]];
            var c = vertices[indices[i + 2]];
            var normal = Unit(Vector3.Cross(b.Position - a.Position, c.Position - a.Position));
            flat[i] = a with { Normal = normal };
            flat[i + 1] = b with { Normal = normal };
            flat[i + 2] = c with { Normal = normal };
            sequence[i] = (uint)i;
            sequence[i + 1] = (uint)i + 1;
            sequence[i + 2] = (uint)i + 2;
        }

        return (flat, sequence);
    }

    private static Vector3 Unit(Vector3 v)
    {
        var length = v.Length();
        return length > 0 && float.IsFinite(length) ? v / length : Vector3.Zero;
    }

    private static uint Color(ReadOnlySpan<float> rgba)
    {
        static uint Byte(float value) => (uint)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
        return Byte(rgba[0]) | (Byte(rgba[1]) << 8) | (Byte(rgba[2]) << 16) | ((rgba.Length > 3 ? Byte(rgba[3]) : 255u) << 24);
    }

    private static (Vector3 Min, Vector3 Max) Box(ReadOnlySpan<MeshFileVertex> vertices)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var vertex in vertices)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }

        return (min, max);
    }

    private static unsafe Vector4 Sphere(ReadOnlySpan<MeshFileVertex> vertices)
    {
        fixed (MeshFileVertex* v = vertices)
        {
            var bounds = MeshOptimizer.ComputeSphereBounds((float*)v, vertices.Length, (Brutal.ByteSize64)sizeof(MeshFileVertex), null, default);
            return new Vector4(bounds.Center.X, bounds.Center.Y, bounds.Center.Z, bounds.Radius);
        }
    }

    private static MeshFileTexture[] Textures(GltfDocument document, Func<int, AssetName> imageName, List<byte> strings)
    {
        var textures = document.Root.Textures ?? [];
        var samplers = document.Root.Samplers ?? [];
        var cooked = new MeshFileTexture[textures.Length];
        for (var t = 0; t < textures.Length; t++)
        {
            // KHR_texture_basisu's KTX2 image wins over the fallback: the texture importer transcodes it to BC7.
            var image = textures[t].Extensions?.Basisu?.Source ?? textures[t].Source!.Value;
            var name = Encoding.ASCII.GetBytes(imageName(image).Value);
            var sampler = textures[t].Sampler is { } s ? samplers[s] : new GltfSampler();
            cooked[t] = new MeshFileTexture(
                (uint)strings.Count, (uint)name.Length, (ushort)sampler.MagFilter, (ushort)sampler.MinFilter, (ushort)sampler.WrapS, (ushort)sampler.WrapT);
            strings.AddRange(name);
        }

        return cooked;
    }

    private static MeshFileMaterial[] Materials(GltfDocument document)
    {
        var materials = document.Root.Materials ?? [];
        var cooked = new MeshFileMaterial[materials.Length];
        for (var m = 0; m < materials.Length; m++)
        {
            var material = materials[m];
            var pbr = material.PbrMetallicRoughness ?? new GltfPbr();
            var color = pbr.BaseColorFactor!; // GltfDocument refused a null factor
            var emissive = material.EmissiveFactor!;
            cooked[m] = new MeshFileMaterial(
                new Vector4(color[0], color[1], color[2], color[3]),
                new Vector4(emissive[0], emissive[1], emissive[2], material.Extensions?.EmissiveStrength?.EmissiveStrength ?? 1),
                pbr.MetallicFactor,
                pbr.RoughnessFactor,
                material.NormalTexture?.Scale ?? 1,
                material.OcclusionTexture?.Strength ?? 1,
                material.AlphaCutoff,
                material.AlphaMode switch { "MASK" => MeshFileAlphaMode.Mask, "BLEND" => MeshFileAlphaMode.Blend, _ => MeshFileAlphaMode.Opaque },
                material.DoubleSided ? 1u : 0u,
                0,
                Slot(pbr.BaseColorTexture),
                Slot(pbr.MetallicRoughnessTexture),
                Slot(material.NormalTexture),
                Slot(material.OcclusionTexture),
                Slot(material.EmissiveTexture));
        }

        return cooked;
    }

    private static MeshFileTextureSlot Slot(GltfTextureInfo? info)
    {
        if (info is null)
        {
            return MeshFileTextureSlot.None;
        }

        var transform = info.Extensions?.TextureTransform;
        var texCoord = transform?.TexCoord ?? info.TexCoord;
        if (texCoord > 1)
        {
            throw new InvalidDataException($"A material samples TEXCOORD_{texCoord}; cooked meshes keep TEXCOORD_0 and TEXCOORD_1.");
        }

        return transform is null
            ? new MeshFileTextureSlot(info.Index!.Value, (uint)texCoord, Vector2.Zero, 0, Vector2.One, 0)
            : new MeshFileTextureSlot(
                info.Index!.Value,
                (uint)texCoord,
                new Vector2(transform.Offset![0], transform.Offset[1]), // GltfDocument refused a null offset or scale
                transform.Rotation,
                new Vector2(transform.Scale![0], transform.Scale[1]),
                0);
    }

    // The whole mesh, a primitive at a time: each welded, optimised and split into meshlets before it is appended.
    private sealed class Builder
    {
        public int MaxElements { get; init; }

        public long SourceVertices { get; set; }

        public long SourceIndices { get; set; }

        public List<MeshFileVertex> Vertices { get; } = [];

        public List<uint> Indices { get; } = [];

        public List<MeshFileSubmesh> Submeshes { get; } = [];

        public List<MeshFileMeshlet> Meshlets { get; } = [];

        public List<uint> MeshletVertices { get; } = [];

        public List<byte> MeshletTriangles { get; } = [];

        public unsafe void Add(MeshFileVertex[] source, uint[] sourceIndices, int? material, string what)
        {
            var vertexSize = (Brutal.ByteSize64)sizeof(MeshFileVertex);
            var remap = new int[source.Length];
            var welded = new uint[sourceIndices.Length];
            int unique;
            MeshFileVertex[] weldedVertices;
            fixed (int* map = remap)
            fixed (uint* from = sourceIndices)
            fixed (uint* to = welded)
            fixed (MeshFileVertex* v = source)
            {
                unique = (int)(long)MeshOptimizer.GenerateVertexRemap(map, (int*)from, sourceIndices.Length, v, source.Length, vertexSize);
                weldedVertices = new MeshFileVertex[unique];
                fixed (MeshFileVertex* w = weldedVertices)
                {
                    MeshOptimizer.RemapVertexBuffer(w, v, source.Length, vertexSize, map);
                }

                MeshOptimizer.RemapIndexBuffer((int*)to, (int*)from, sourceIndices.Length, map);
            }

            var (vertices, indices) = SplitSharedVertices(weldedVertices, DropDegenerate(welded));
            if (indices.Length == 0)
            {
                return; // nothing visible: every triangle had a repeated vertex once welded
            }

            fixed (uint* to = indices)
            fixed (MeshFileVertex* w = vertices)
            {
                MeshOptimizer.OptimizeVertexCache((int*)to, (int*)to, indices.Length, vertices.Length);
                unique = (int)(long)MeshOptimizer.OptimizeVertexFetch(w, (int*)to, indices.Length, w, vertices.Length, vertexSize);
            }

            vertices = vertices[..unique]; // vertices only degenerate triangles used are gone

            if ((long)Vertices.Count + unique > MeshFile.MaxElements || (long)Indices.Count + indices.Length > MeshFile.MaxElements)
            {
                throw new InvalidDataException($"The model's scene has more than {MeshFile.MaxElements} vertices or indices once {what} is added.");
            }

            var firstIndex = (uint)Indices.Count;
            var firstMeshlet = (uint)Meshlets.Count;
            var vertexBase = (uint)Vertices.Count;
            var meshletCount = BuildMeshlets(vertices, indices, vertexBase);
            Vertices.AddRange(vertices);
            foreach (var index in indices)
            {
                Indices.Add(vertexBase + index);
            }

            Submeshes.Add(new MeshFileSubmesh(
                firstIndex, (uint)indices.Length, firstMeshlet, (uint)meshletCount, material is { } m ? (uint)m : MeshFileSubmesh.NoMaterial, 0, 0, 0));
        }

        // Triangles with a repeated vertex after welding cover no area; the GPU would only discard them.
        private static uint[] DropDegenerate(uint[] indices)
        {
            var kept = 0;
            for (var t = 0; t < indices.Length; t += 3)
            {
                var (a, b, c) = (indices[t], indices[t + 1], indices[t + 2]);
                if (a != b && b != c && a != c)
                {
                    (indices[kept], indices[kept + 1], indices[kept + 2]) = (a, b, c);
                    kept += 3;
                }
            }

            return indices[..kept];
        }

        // meshoptimizer's vertex cache optimiser and meshlet builder cost the square of a vertex's triangle count, so a fan
        // around one vertex is quadratic. A vertex gets a fresh copy for each further MaxValence triangles, which keeps
        // the work linear and draws the same; real meshes rarely reach it (a UV sphere's pole has one per segment).
        private static (MeshFileVertex[] Vertices, uint[] Indices) SplitSharedVertices(MeshFileVertex[] vertices, uint[] indices)
        {
            var uses = new int[vertices.Length];
            foreach (var index in indices)
            {
                uses[index]++;
            }

            var copies = 0L;
            foreach (var count in uses)
            {
                copies += (count - 1) / MaxValence;
            }

            if (copies == 0)
            {
                return (vertices, indices);
            }

            var split = new MeshFileVertex[vertices.Length + copies];
            vertices.CopyTo(split, 0);
            var current = new uint[vertices.Length]; // the copy each vertex's next triangles use
            for (var v = 0; v < current.Length; v++)
            {
                current[v] = (uint)v;
            }

            Array.Clear(uses);
            var next = (uint)vertices.Length;
            for (var i = 0; i < indices.Length; i++)
            {
                var v = indices[i];
                if (uses[v] == MaxValence)
                {
                    split[next] = vertices[v];
                    current[v] = next++;
                    uses[v] = 0;
                }

                uses[v]++;
                indices[i] = current[v];
            }

            return (split, indices);
        }

        private unsafe int BuildMeshlets(MeshFileVertex[] vertices, uint[] indices, uint vertexBase)
        {
            const int maxVertices = MeshFile.MaxMeshletVertices;
            const int maxTriangles = MeshFile.MaxMeshletTriangles;
            var bound = (int)(long)MeshOptimizer.BuildMeshletsBound(indices.Length, (Brutal.ByteSize64)maxVertices, (Brutal.ByteSize64)maxTriangles);
            var meshlets = new MeshOptMeshlet[bound];
            var meshletVertices = new int[bound * maxVertices];
            var meshletTriangles = new byte[bound * maxTriangles * 3];
            var stride = (Brutal.ByteSize64)sizeof(MeshFileVertex);
            fixed (MeshOptMeshlet* m = meshlets)
            fixed (int* mv = meshletVertices)
            fixed (byte* mt = meshletTriangles)
            fixed (uint* i = indices)
            fixed (MeshFileVertex* v = vertices)
            {
                var count = (int)(long)MeshOptimizer.BuildMeshlets(m, mv, mt, (int*)i, indices.Length, (float*)v, vertices.Length, stride, (Brutal.ByteSize64)maxVertices, (Brutal.ByteSize64)maxTriangles, ConeWeight);
                for (var k = 0; k < count; k++)
                {
                    var meshlet = meshlets[k];
                    MeshOptimizer.OptimizeMeshlet(mv + meshlet.VertexOffset, mt + meshlet.TriangleOffset, meshlet.TriangleCount, meshlet.VertexCount);
                    var bounds = MeshOptimizer.ComputeMeshletBounds(mv + meshlet.VertexOffset, mt + meshlet.TriangleOffset, meshlet.TriangleCount, (float*)v, vertices.Length, stride);
                    Meshlets.Add(new MeshFileMeshlet(
                        (uint)MeshletVertices.Count,
                        (uint)MeshletTriangles.Count,
                        (uint)meshlet.VertexCount,
                        (uint)meshlet.TriangleCount,
                        new Vector4(bounds.Center.X, bounds.Center.Y, bounds.Center.Z, bounds.Radius),
                        new Vector4(bounds.ConeApex.X, bounds.ConeApex.Y, bounds.ConeApex.Z, 0),
                        new Vector4(bounds.ConeAxis.X, bounds.ConeAxis.Y, bounds.ConeAxis.Z, bounds.ConeCutoff)));
                    for (var j = 0; j < meshlet.VertexCount; j++)
                    {
                        MeshletVertices.Add(vertexBase + (uint)meshletVertices[meshlet.VertexOffset + j]);
                    }

                    var triangleBytes = meshlet.TriangleCount * 3;
                    for (var j = 0; j < triangleBytes; j++)
                    {
                        MeshletTriangles.Add(meshletTriangles[meshlet.TriangleOffset + j]);
                    }

                    while (MeshletTriangles.Count % 4 != 0)
                    {
                        MeshletTriangles.Add(0);
                    }
                }

                return count;
            }
        }
    }
}
