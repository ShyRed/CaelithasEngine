using System.Collections.Immutable;
using Brutal.SlangApi;

namespace CaelithasEngine.Rendering.Shaders;

// Reads the parts of Slang's reflection a pipeline needs into a ShaderLayout. The layout belongs to the linked
// program, so this runs before the program is released.
internal static unsafe class SlangLayoutReader
{
    public static bool TryRead(ProgramLayout program, ShaderRequest request, out ShaderLayout layout, out string problem)
    {
        layout = ShaderLayout.Empty;
        var count = (int)Slang.PInvoke.spReflection_getEntryPointCount(program);
        if (count != request.EntryPoints.Length)
        {
            problem = $"Slang reflected {count} entry points for {request.Module}, not the {request.EntryPoints.Length} requested.";
            return false;
        }

        var entryPoints = ImmutableArray.CreateBuilder<ShaderEntryPoint>(count);
        var size = stackalloc ulong[3];
        for (var i = 0; i < count; i++)
        {
            var entryPoint = Slang.PInvoke.spReflection_getEntryPointByIndex(program, (ulong)i);
            var slangStage = Slang.PInvoke.spReflectionEntryPoint_getStage(entryPoint);
            if (!TryStage(slangStage, out var stage))
            {
                problem = $"The entry point '{request.EntryPoints[i]}' of {request.Module} is a {slangStage} shader, which the engine doesn't use. " +
                    "Use a vertex, fragment, compute, task or mesh shader.";
                return false;
            }

            size[0] = size[1] = size[2] = 0;
            if (stage is ShaderStage.Compute or ShaderStage.Task or ShaderStage.Mesh)
            {
                Slang.PInvoke.spReflectionEntryPoint_getComputeThreadGroupSize(entryPoint, 3, size);
            }

            entryPoints.Add(new ShaderEntryPoint(request.EntryPoints[i], stage, (int)size[0], (int)size[1], (int)size[2]));
        }

        var globals = Slang.PInvoke.spReflection_getGlobalParamsTypeLayout(program);
        var bindings = ImmutableArray.CreateBuilder<ShaderBinding>();
        for (long set = 0; set < globals.GetDescriptorSetCount(); set++)
        {
            for (long range = 0; range < globals.GetDescriptorSetDescriptorRangeCount(set); range++)
            {
                if (globals.GetDescriptorSetDescriptorRangeCategory(set, range) == ParameterCategory.PushConstantBuffer)
                {
                    continue;
                }

                var descriptors = globals.GetDescriptorSetDescriptorRangeDescriptorCount(set, range);
                bindings.Add(new ShaderBinding(
                    (int)globals.GetDescriptorSetSpaceOffset(set),
                    (int)globals.GetDescriptorSetDescriptorRangeIndexOffset(set, range),
                    Kind(globals.GetDescriptorSetDescriptorRangeType(set, range)),
                    descriptors < 0 ? 0 : (int)descriptors));
            }
        }

        bindings.Sort(static (a, b) => a.Set != b.Set ? a.Set.CompareTo(b.Set) : a.Binding.CompareTo(b.Binding));

        var pushConstantBytes = 0;
        var parameters = Slang.PInvoke.spReflection_GetParameterCount(program);
        for (uint i = 0; i < parameters; i++)
        {
            var parameter = Slang.PInvoke.spReflection_GetParameterByIndex(program, i);
            var type = parameter.GetTypeLayout();
            if (type.GetParameterCategory() == ParameterCategory.PushConstantBuffer)
            {
                var bytes = (int)(nuint)type.GetElementTypeLayout().GetSize(ParameterCategory.Uniform);
                pushConstantBytes = Math.Max(pushConstantBytes, bytes);
            }
        }

        layout = new ShaderLayout(entryPoints.MoveToImmutable(), bindings.ToImmutable(), pushConstantBytes);
        problem = "";
        return true;
    }

    private static bool TryStage(Stage stage, out ShaderStage result)
    {
        (var known, result) = stage switch
        {
            Stage.Vertex => (true, ShaderStage.Vertex),
            Stage.Fragment or Stage.Pixel => (true, ShaderStage.Fragment),
            Stage.Compute => (true, ShaderStage.Compute),
            Stage.Amplification => (true, ShaderStage.Task),
            Stage.Mesh => (true, ShaderStage.Mesh),
            _ => (false, default),
        };
        return known;
    }

    private static ShaderDescriptorKind Kind(BindingType type) => type switch
    {
        BindingType.Sampler => ShaderDescriptorKind.Sampler,
        BindingType.Texture => ShaderDescriptorKind.SampledImage,
        BindingType.CombinedTextureSampler => ShaderDescriptorKind.CombinedImageSampler,
        BindingType.MutableTexture => ShaderDescriptorKind.StorageImage,
        BindingType.ConstantBuffer => ShaderDescriptorKind.UniformBuffer,
        BindingType.RawBuffer or BindingType.MutableRawBuffer => ShaderDescriptorKind.StorageBuffer,
        BindingType.TypedBuffer => ShaderDescriptorKind.UniformTexelBuffer,
        BindingType.MutableTypedBuffer => ShaderDescriptorKind.StorageTexelBuffer,
        BindingType.RayTracingAccelerationStructure => ShaderDescriptorKind.AccelerationStructure,
        BindingType.InputRenderTarget => ShaderDescriptorKind.InputAttachment,
        _ => ShaderDescriptorKind.Unknown,
    };
}
