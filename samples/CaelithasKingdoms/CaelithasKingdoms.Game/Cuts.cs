namespace CaelithasKingdoms.Game;

internal enum WishKind
{
    // To another world, once it is ready.
    World,

    // Back to where the player stood at home.
    Home,

    // To the ground of the world they are on.
    Land,
}

// Where the player wants to be. A run's wish must work: if it can't, the run fails, where a player reads a line instead.
internal readonly record struct Wish(WishKind Kind, OtherWorld? World = null, bool IsRun = false);

// The cuts between places. There is one wish, and a newer one takes the place of an older at any time: it is read only when the
// picture is black, or when it is open again, so no click is lost while the curtain moves. Owned by the main thread.
internal sealed class Cuts(Func<Wish, bool> isReady, Action<Wish> carryOut)
{
    private Curtain _curtain;

    // What the cut that is on its way has done; null before it is made.
    private Wish? _done;

    // What the player still waits for; null for nothing.
    public Wish? Wish { get; private set; }

    public bool IsOpen => _curtain.IsOpen;

    public bool IsDown => _curtain.IsDown;

    // The world the picture closes or opens for right now; null while it is still, open or black, and for a cut to anywhere else.
    public OtherWorld? Moving => IsOpen || IsDown ? null : (_done ?? Wish)?.World;

    // 0 open to 1 black.
    public float Black => _curtain.Black;

    // The same click again, while the picture is still dark from the first, asks for nothing more.
    public void Want(Wish wish) => Wish = wish == _done ? null : wish;

    public void Forget() => Wish = null;

    // The morning ends: nothing is wanted, and the curtain is open.
    public void Clear() => (Wish, _done, _curtain) = (null, null, default);

    // Once a Frame. isThere: whether what the last cut showed is there. Allocates only when a cut begins.
    public void Advance(double delta, bool isThere)
    {
        if (!_curtain.IsOpen)
        {
            _curtain.Advance(delta, isThere);
            if (_curtain.IsOpen)
            {
                _done = null;
            }
        }
        else if (Wish is { } wish && isReady(wish))
        {
            _curtain = Curtain.Before(CarryOut);
        }
    }

    // What is wanted now, not what was when the curtain began to fall. If that is no longer anything, or not ready yet, the picture
    // opens again where it was.
    private void CarryOut()
    {
        if (Wish is { } wish && isReady(wish))
        {
            (Wish, _done) = (null, wish);
            carryOut(wish);
        }
    }
}
