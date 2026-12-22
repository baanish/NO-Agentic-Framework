namespace NoAgenticFramework.Shared;

/// <summary>When the plugin lets the game's command-line start (<c>-autoHost</c>, <c>-autoConnect</c>) and a <c>--join</c> client's join go on.</summary>
public static class StartRules
{
    /// <summary>
    /// The start goes on once the main menu has finished starting up and the Encyclopedia lists every awaited key
    /// (<see cref="Protocol.AwaitKeysFileName"/>), or after <see cref="Protocol.AwaitKeysTimeoutS"/> held, whatever it still
    /// lacks. The game's own start awaits only MainMenu.WaitForLoaded, but the menu's last startup step (MainMenu.StartAsync:
    /// SetGameState(Menu), then SetupGame) runs when MainMenuResourceLoader.FinishLoad's task ends, which a content addon
    /// host such as Blueprinter can extend. A mission started in between is set back to game state Menu, and its ready gate
    /// never opens. The game state alone can't tell, since that host can run a temporary single-player game inside the task,
    /// so <paramref name="startupLoaded"/> says whether the task has ended.
    /// </summary>
    public static bool StartGoesOn(bool menuStarted, bool startupLoaded, int missingKeys, double heldS) =>
        heldS > Protocol.AwaitKeysTimeoutS || (menuStarted && startupLoaded && missingKeys == 0);
}
