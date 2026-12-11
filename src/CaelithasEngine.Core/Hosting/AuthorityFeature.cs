namespace CaelithasEngine.Core.Hosting;

/// <summary>Makes the app an Authority: the host creates the <see cref="GameContext.Simulation"/> scheduler for its Tick.</summary>
/// <remarks>Added by <see cref="CoreFeatures.UseAuthority"/>. The Authority thread, the World and the Tick loop start here.</remarks>
public sealed class AuthorityFeature : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UseAuthority()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Authority;

    /// <inheritdoc/>
    protected internal override void Start(GameContext game)
    {
        // M0 slice 7 starts the Authority thread, the World and the Tick loop here.
    }
}
