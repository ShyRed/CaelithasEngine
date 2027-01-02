using CaelithasEngine.Core.Actions;

namespace CaelithasKingdoms.Game;

/// <summary>The sample's gameplay Actions: walking the ground at dawn, time warp and the pause Screen.</summary>
internal static class KingdomsActions
{
    /// <summary>The on-foot map, the Local Player's only one for now.</summary>
    public static readonly ActionMap OnFoot = new("OnFoot");

    /// <summary>Walk: forward, back and sideways.</summary>
    public static readonly Axis2DAction Move = new(OnFoot, "Move", Binding.Wasd, DeviceInput.LeftStick);

    /// <summary>Turn and look up or down.</summary>
    public static readonly Axis2DAction Look = new(OnFoot, "Look", Binding.Arrows, DeviceInput.RightStick);

    /// <summary>The same with the mouse: how far it moved, which is no rate, so it is an Action of its own.</summary>
    public static readonly Axis2DAction MouseLook = new(OnFoot, "MouseLook", DeviceInput.MouseMotion);

    /// <summary>Looks from behind the player instead of from their eyes, and back.</summary>
    public static readonly ButtonAction SwitchView = new(OnFoot, "SwitchView", Key.V, PadButton.RightStick);

    /// <summary>Nearer to the player and farther, seen from behind: the notches of the wheel are its Y.</summary>
    public static readonly Axis2DAction Zoom = new(OnFoot, "Zoom", DeviceInput.MouseWheel);

    /// <summary>Jump.</summary>
    public static readonly ButtonAction Jump = new(OnFoot, "Jump", Key.Space, PadButton.South);

    /// <summary>Use what is in front of the player.</summary>
    public static readonly ButtonAction Interact = new(OnFoot, "Interact", Key.E, PadButton.West);

    /// <summary>Run while held.</summary>
    public static readonly ButtonAction Sprint = new(OnFoot, "Sprint", Key.ShiftLeft, PadButton.LeftStick);

    /// <summary>While held, looks around without steering there, from whatever the player rides; on letting go the view comes back.</summary>
    public static readonly ButtonAction LookFreely = new(OnFoot, "LookFreely", MouseButton.Right, PadButton.LeftShoulder);

    /// <summary>On a horse: one gait faster for each press, as sprinting is on foot.</summary>
    public static readonly ButtonAction Faster = new(OnFoot, "Faster", Key.ShiftLeft);

    /// <summary>On a horse: one gait slower for each press.</summary>
    public static readonly ButtonAction Slower = new(OnFoot, "Slower", Key.S);

    /// <summary>On a horse: how far this stick is tilted picks the gait.</summary>
    public static readonly Axis2DAction Gait = new(OnFoot, "Gait", DeviceInput.LeftStick);

    /// <summary>Open the Realm's map.</summary>
    public static readonly ButtonAction OpenMap = new(OnFoot, "Map", Key.M, PadButton.North);

    /// <summary>Time warp: each press turns it on or off.</summary>
    public static readonly ButtonAction TimeWarp = new(OnFoot, "TimeWarp", Key.T, PadButton.RightShoulder);

    /// <summary>Opens the pause Screen, and closes it again.</summary>
    public static readonly ButtonAction Pause = new(OnFoot, "Pause", Key.Escape, PadButton.Start);
}
