using NoAgenticFramework.Shared;
using static NoAgenticFramework.Shared.ActivationRules;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The no-activate hook's decision on each activation of the game window.</summary>
internal static class ActivationRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("the no-activate hook lets a title-bar press and a taskbar click through and refuses an activation with no person behind it", PersonsActivations),
    };

    static void PersonsActivations()
    {
        Expect(PersonsActivation(mouse: true, leftButtonDown: false, CursorOver.Elsewhere, recentInput: false), "a click Windows marks as one");
        Expect(PersonsActivation(mouse: false, leftButtonDown: true, CursorOver.GameWindow, recentInput: true), "the left button pressed on the game window's title bar");
        Expect(PersonsActivation(mouse: false, leftButtonDown: false, CursorOver.Taskbar, recentInput: true), "the game's taskbar button clicked");
        Expect(!PersonsActivation(mouse: false, leftButtonDown: false, CursorOver.Taskbar, recentInput: false), "Windows activating the game while the cursor rests on the taskbar");
        Expect(!PersonsActivation(mouse: false, leftButtonDown: false, CursorOver.GameWindow, recentInput: true), "the game's own request while the cursor rests on its window");
        Expect(!PersonsActivation(mouse: false, leftButtonDown: true, CursorOver.Elsewhere, recentInput: true), "a press in another app's window");
        Expect(!PersonsActivation(mouse: false, leftButtonDown: false, CursorOver.Elsewhere, recentInput: false), "the game's own request at launch");
    }
}
