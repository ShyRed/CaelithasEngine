using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering;

// Giving materials back.
public sealed unsafe partial class Renderer
{
    /// <summary>Gives back a material that nothing uses any more: its record on the GPU and its textures.</summary>
    /// <remarks>
    /// <para>
    /// Call it for the materials of meshes and terrains you made and are done with, as at the end of a level: the renderer keeps
    /// every material it ever drew until then. Dispose the meshes and remove the terrains first. It doesn't wait for the GPU.
    /// </para>
    /// <para>
    /// A texture that several materials share stays until the last of them is given back. Then one the material names as a
    /// <see cref="Streaming.Texture"/>, as <see cref="CreateTexture"/> and <see cref="CreateMaterial"/> make them, leaves the GPU; one named
    /// by a handle stays with <c>game.Assets</c>. The renderer knows a material from the first Frame it draws. One it hasn't drawn
    /// yet, as of a planet still far away, doesn't hold a shared texture, but brings it back once it is drawn: the texture streams in again.
    /// </para>
    /// <para>The material itself doesn't change: drawing with it again gives it a new record.</para>
    /// </remarks>
    /// <param name="material">The material.</param>
    /// <returns>Whether there was anything to give back; false too for another renderer's material, and once this one is disposed of.</returns>
    /// <exception cref="InvalidOperationException">A mesh, a terrain or a grass layer still has it, or it is <see cref="Material.Default"/>.</exception>
    /// <example>
    /// <code>
    /// renderer.RemoveMesh(instance);
    /// trunk.Dispose();
    /// renderer.RemoveMaterial(bark);
    /// </code>
    /// </example>
    public bool RemoveMaterial(Material material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (material == Material.Default)
        {
            throw new InvalidOperationException("Material.Default can't be given back: every mesh made without a material draws with it.");
        }

        // Everything went with the renderer, which a host disposes of before the scene that asks.
        if (_disposed)
        {
            return false;
        }

        return UserOf(material) is { } user
            ? throw new InvalidOperationException($"The material can't be given back yet: {user}.")
            : _materials.Remove(material);
    }

    // Who still has a material, and what to do about it; null for nobody.
    private string? UserOf(Material material)
    {
        foreach (var mesh in _meshBuffer.Rows)
        {
            if (mesh is null)
            {
                continue;
            }

            if (Array.IndexOf(mesh.MaterialSlots, material) is var slot and >= 0)
            {
                return $"a mesh ({mesh}) has it in material slot {slot}. Dispose the mesh first if you made it, or give it other materials with SetMaterials";
            }

            // A bake goes on with the materials it began with, whatever SetMaterials gave the mesh since.
            if (mesh.Impostor is { } impostor
                && ((impostor.State is ImpostorState.Probing or ImpostorState.Queued or ImpostorState.Baking && Array.IndexOf(impostor.Baked, material) >= 0)
                    || Array.IndexOf(impostor.QuickBaked, material) >= 0))
            {
                return $"the Impostor of a mesh ({mesh}) is still being baked from it. Wait for the mesh's IsImpostorSettled, or dispose the mesh first";
            }
        }

        for (var i = 0; i < _content.Terrains.Count; i++)
        {
            if (_content.Terrains[i].Layers is { } layers && Array.IndexOf(layers, material) is var layer and >= 0)
            {
                return $"terrain {i} of Terrains has it as its {(TerrainLayerName)layer} layer. Remove the terrain first, or give it another TerrainMaterial";
            }
        }

        return _content.Grass?.HasCards(material) == true ? "a grass layer has it as its Cards. Remove the layer first, or set its Cards" : null;
    }

    // The Materials a removed terrain made from texture handles; the textures stay with the Asset library.
    private void RemoveLayers(TerrainInstance terrain)
    {
        foreach (var made in terrain.Made)
        {
            _materials.Remove(made);
        }
    }

    // TerrainInstance.Layers' order.
    private enum TerrainLayerName
    {
        Shore,
        Flat,
        Slope,
        Steep,
    }
}
