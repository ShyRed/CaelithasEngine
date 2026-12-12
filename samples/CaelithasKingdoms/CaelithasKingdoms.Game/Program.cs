using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using CaelithasEngine.UI;
using CaelithasKingdoms;

[module: System.Runtime.CompilerServices.SkipLocalsInit]

// Placeholder until the main menu (docs/plans/m1-slices-ui-and-sample.md, slice 14): the BRUTAL splash, then the
// Credits. Close the window to quit.
using var app = EngineApp.CreateBuilder(args)
    .UseClient()
    .UsePlatform()
    .UseAssets()
    .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = KingdomsInfo.Title } })
    .UseImGui()
    .Build();

app.Context.Ui.Show(new CreditsScreen(Credits.Load()));
return app.Run();
