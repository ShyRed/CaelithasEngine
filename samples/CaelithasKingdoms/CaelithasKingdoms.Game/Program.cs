using CaelithasKingdoms.Game;

[module: System.Runtime.CompilerServices.SkipLocalsInit]

// The BRUTAL splash, then the main menu (MainMenuScreen). Settings are saved in the player's settings folder when the
// player leaves Settings and when the game stops.
using var app = KingdomsGame.Build(args);
return KingdomsGame.Run(app);
