# Single-player is an in-process Authority over a loopback Transport

Every game, even a solo one, runs an Authority. In single-player and splitscreen the Authority runs on its own thread in the game process and talks to the client world through a lock-free loopback Transport. Hosting for LAN or internet adds a network Transport to the same Authority. A Dedicated Server is the same Authority without a client.

We chose this over a "local mode" that skips networking. A local mode is the classic source of bugs that only show up in multiplayer. The extra cost is one memory copy per message, which we accept.

**Until M5's loopback Transport exists,** state crosses between Tick and Frame as `Snapshots<T>`: copied rows with their Tick's time, and no shared objects. The Transport will carry the same rows. No client code reads the World.
