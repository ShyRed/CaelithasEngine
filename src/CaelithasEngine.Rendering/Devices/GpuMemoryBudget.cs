namespace CaelithasEngine.Rendering.Devices;

/// <summary>How much device-local memory the app uses, and how much the OS lets it use, from <c>VK_EXT_memory_budget</c>.</summary>
/// <remarks>
/// The budget moves as other apps take memory. Pools and streaming stay under <see cref="Share"/> of it, so a spike from
/// another app or the compositor does not push the game into paging (rendering.md, "Vulkan baseline and device").
/// </remarks>
/// <param name="UsedBytes">Device-local bytes this process uses now, on all device-local heaps.</param>
/// <param name="BudgetBytes">Device-local bytes this process may use before the OS starts paging.</param>
public readonly record struct GpuMemoryBudget(ulong UsedBytes, ulong BudgetBytes)
{
    /// <summary>The share of the budget the renderer fills at most, in percent.</summary>
    public const int Share = 90;

    /// <summary>The bytes still free under <see cref="Share"/> of the budget; zero when over it.</summary>
    public ulong FreeBytes
    {
        get
        {
            var limit = (ulong)((UInt128)BudgetBytes * Share / 100);
            return limit > UsedBytes ? limit - UsedBytes : 0;
        }
    }

    /// <summary>Whether <paramref name="bytes"/> more stay within <see cref="Share"/> of the budget.</summary>
    public bool Fits(ulong bytes) => bytes <= FreeBytes;
}
