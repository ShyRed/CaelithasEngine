using CaelithasEngine.Core.Actions;

namespace CaelithasKingdoms.Game;

/// <summary>The sample's gameplay Actions. M1 has no gameplay yet: they exist so the Controls Screen has rows to rebind.</summary>
internal static class KingdomsActions
{
    /// <summary>The on-foot map, the Local Player's only one for now.</summary>
    public static readonly ActionMap OnFoot = new("OnFoot");

    /// <summary>Jump.</summary>
    public static readonly ButtonAction Jump = new(OnFoot, "Jump", Key.Space, PadButton.South);

    /// <summary>Use what is in front of the player.</summary>
    public static readonly ButtonAction Interact = new(OnFoot, "Interact", Key.E, PadButton.West);

    /// <summary>Run while held.</summary>
    public static readonly ButtonAction Sprint = new(OnFoot, "Sprint", Key.ShiftLeft, PadButton.LeftStick);

    /// <summary>Open the Realm's map.</summary>
    public static readonly ButtonAction OpenMap = new(OnFoot, "Map", Key.M, PadButton.North);
}
