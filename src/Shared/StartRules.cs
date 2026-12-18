namespace NoAgenticFramework.Shared;

/// <summary>When the plugin lets the game's command-line start (<c>-autoHost</c>, <c>-autoConnect</c>) and a <c>--join</c> client's join go on.</summary>
public static class StartRules
{
    /// <summary>
    /// The start goes on once the main menu has finished starting up and the Encyclopedia lists every awaited key
    /// (<see cref="Protocol.AwaitKeysFileName"/>), or after <see cref="Protocol.AwaitKeysTimeoutS"/> held, whatever it still lacks.
    /// The game's own start awaits only MainMenu.WaitForLoaded, which ends once MainMenuResourceLoader.FinishLoad sets the menu
    /// Loaded. The menu's last startup step (MainMenu.StartAsync: GameManager.SetGameState(Menu), then GameManager.SetupGame)
    /// runs when FinishLoad's task ends, and a content addon host can extend that task (Blueprinter awaits its own startup
    /// there). A mission started in between is set back to game state Menu when the step runs, and its ready gate never opens.
    /// </summary>
    public static bool StartGoesOn(bool menuStarted, int missingKeys, double heldS) =>
        heldS > Protocol.AwaitKeysTimeoutS || (menuStarted && missingKeys == 0);
}
