# CaelithasEngine.Platform

Windows, displays, keyboard, mouse and gamepads through SDL3, with a headless `FakePlatform` for tests. Microphones, clipboard and file dialogs come later.

```csharp
using var app = EngineApp.CreateBuilder(args)
    .UseClient(Menu.Map)   // the Frame loop and the Local Player's Actions
    .UsePlatform()         // SDL3; pass a FakePlatform in tests
    .Build();
var window = app.Context.Platform.CreateWindow(new WindowOptions { Title = "My game" });
app.Run();                 // Frames until the last window closes
```

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: `docs/design/platform.md` in the repository.
