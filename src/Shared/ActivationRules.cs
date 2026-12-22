namespace NoAgenticFramework.Shared;

/// <summary>
/// Which activations of the game window the no-activate hook lets through as a person's own. Windows sets the hook's fMouse
/// only for some clicks: one on the title bar can arrive without it, and a taskbar button activates through the shell, never
/// as a click in the window. So the cursor's place at that moment tells a person from Windows or the game.
/// </summary>
public static class ActivationRules
{
    /// <summary>Where the cursor is when Windows asks to activate the game window.</summary>
    public enum CursorOver { Elsewhere, GameWindow, Taskbar }

    /// <summary>
    /// Whether an activation is a person's: a click Windows marks as one (<paramref name="mouse"/>), the left button held
    /// over the game's own window (its title bar included), or the cursor on a taskbar just after input
    /// (<paramref name="recentInput"/>, <see cref="RecentInputMs"/>), the click on its button that the shell acts on once the
    /// button is up.
    /// </summary>
    public static bool PersonsActivation(bool mouse, bool leftButtonDown, CursorOver cursor, bool recentInput) =>
        mouse || leftButtonDown && cursor == CursorOver.GameWindow || recentInput && cursor == CursorOver.Taskbar;

    /// <summary>How recent the person's last input is for a taskbar activation to count as their click.</summary>
    public const uint RecentInputMs = 500;
}
