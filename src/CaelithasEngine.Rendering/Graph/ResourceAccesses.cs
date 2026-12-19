using Brutal.VulkanApi;

namespace CaelithasEngine.Rendering.Graph;

/// <summary>What a <see cref="ResourceAccess"/> means to Vulkan: its stages, access, layout and whether it writes.</summary>
/// <param name="Stages">The pipeline stages the use runs in.</param>
/// <param name="Access">Its memory access.</param>
/// <param name="Layout">The image layout the use needs.</param>
/// <param name="IsWrite">Whether it writes the image.</param>
/// <param name="Discards">Whether it ignores the image's previous content, so a transition may start from undefined.</param>
/// <param name="ReadsContent">Whether it needs content an earlier pass wrote.</param>
public readonly record struct AccessInfo(
    VkPipelineStageFlags2 Stages, VkAccessFlags2 Access, VkImageLayout Layout, bool IsWrite, bool Discards, bool ReadsContent);

/// <summary>Maps each <see cref="ResourceAccess"/> to its <see cref="AccessInfo"/>, as the plan and its tests read it.</summary>
public static class ResourceAccesses
{
    // Any shader that may read or write an image: a vertex shader can sample a height map as well as a fragment shader.
    private const VkPipelineStageFlags2 Shaders =
        VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit;

    // The depth test reads and writes in either fragment test stage, and a clear load op writes in the early one.
    private const VkPipelineStageFlags2 DepthTests =
        VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit;

    private const VkAccessFlags2 DepthAccess =
        VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit;

    /// <summary>The stages, access and layout of <paramref name="access"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="access"/> is not a defined value.</exception>
    public static AccessInfo Of(ResourceAccess access) => access switch
    {
        ResourceAccess.ColorWrite => new(
            VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit,
            VkImageLayout.ColorAttachmentOptimal, IsWrite: true, Discards: true, ReadsContent: false),
        ResourceAccess.ColorBlend => new(
            VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit,
            VkImageLayout.ColorAttachmentOptimal, IsWrite: true, Discards: false, ReadsContent: true),
        ResourceAccess.Sampled => new(
            Shaders, VkAccessFlags2.ShaderSampledReadBit, VkImageLayout.ShaderReadOnlyOptimal, IsWrite: false, Discards: false, ReadsContent: true),
        ResourceAccess.StorageRead => new(
            Shaders, VkAccessFlags2.ShaderStorageReadBit, VkImageLayout.General, IsWrite: false, Discards: false, ReadsContent: true),
        ResourceAccess.StorageWrite => new(
            Shaders, VkAccessFlags2.ShaderStorageWriteBit, VkImageLayout.General, IsWrite: true, Discards: false, ReadsContent: false),
        ResourceAccess.TransferSource => new(
            VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.BlitBit, VkAccessFlags2.TransferReadBit, VkImageLayout.TransferSrcOptimal, IsWrite: false, Discards: false, ReadsContent: true),
        ResourceAccess.TransferDestination => new(
            VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.BlitBit | VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit, VkImageLayout.TransferDstOptimal, IsWrite: true, Discards: true, ReadsContent: false),
        ResourceAccess.DepthWrite => new(
            DepthTests, DepthAccess, VkImageLayout.DepthStencilAttachmentOptimal, IsWrite: true, Discards: true, ReadsContent: false),
        ResourceAccess.DepthTest => new(
            DepthTests, DepthAccess, VkImageLayout.DepthStencilAttachmentOptimal, IsWrite: true, Discards: false, ReadsContent: true),
        _ => throw new ArgumentOutOfRangeException(nameof(access), access, "Not a ResourceAccess value."),
    };
}
