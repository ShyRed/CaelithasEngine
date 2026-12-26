using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.UI.Bodies;

// Checks Recipes for the planet Screens on the thread pool, one at a time: a check takes longer than a Frame may. Owned by the
// main thread; a finished one comes over in _done.
internal sealed class BodyChecks
{
    private volatile Checked? _done;
    private Checked? _last;
    private bool _isRunning;

    // Whether none is running or waits to be taken over.
    public bool IsAtRest => !_isRunning;

    // The words for a Recipe, or those for the one before until they are there; null before the first. Allocates only when the
    // Recipe changes.
    public BodyWords? For(in BodyRecipe recipe, BodyOrbit? orbit)
    {
        if (_done is { } done)
        {
            (_last, _done, _isRunning) = (done, null, false);
        }

        var asked = recipe.Orbit is null ? recipe with { Orbit = orbit } : recipe;
        if (!_isRunning && _last?.Recipe != asked)
        {
            _isRunning = true;
            Start(asked);
        }

        return _last?.Words;
    }

    // A method of its own, as its closure would be made in every Frame otherwise.
    private void Start(BodyRecipe recipe) => ThreadPool.UnsafeQueueUserWorkItem(
        _ =>
        {
            BodyWords? words = null;
            try
            {
                words = BodyWords.Of(recipe);
            }
            catch (ArgumentOutOfRangeException)
            {
                // A game's own row or example with a value that has no nearest one: there is nothing to say about it.
            }

            _done = new Checked(recipe, words);
        },
        null);

    private sealed record Checked(BodyRecipe Recipe, BodyWords? Words);
}
