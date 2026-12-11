# The Editor is an optional package, removable by a trimming feature switch

The Editor lives in `CaelithasEngine.Editor`, and no other package depends on it. Features expose inspection interfaces, and the Editor consumes them.

Two decisions decide whether a build has the Editor:

- **At build time:** whether the game references the package, and whether the `CaelithasEngine.Editor.IsSupported` feature switch is set to false. When it is false, the trimmer removes all Editor code.
- **At run time,** when the Editor is supported: whether it may open. By default it may in Debug builds or with `--editor`.

We rejected a separate editor executable because the Editor must inspect the running game, multiplayer included, without a second process.
