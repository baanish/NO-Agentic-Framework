using System.Collections.Generic;
using HarmonyLib;
using NoAgenticFramework.Shared;
using Rewired;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Decision 7, for every run and launch session but <c>launch --input</c>: switches off every Keyboard and Joystick map on
/// the player's Rewired player (ChatBox's pattern, ChatBox.cs:54-61, widened to joysticks) and Rewired's Mouse controller
/// itself, leaving the Mouse maps as the game and mods set them, since a scroll reads them to tell whether the wheel would
/// reach Zoom View (<see cref="InputController.Scroll"/>); and holds
/// GameplayUI.AllowPauseKeybind false for GameplayUI.Update alone, which keeps Escape from pausing (GameplayUI.cs:267, 286) and
/// leaves the flag as the game and mods set it everywhere else, since a mod reads it false as chat owning the keyboard. The maps
/// and the mouse are re-asserted every frame, since the game turns the maps back on (ChatBox.cs:72-84). A key or mouse button that still goes down, which a mod's own hotkey could read
/// through UnityEngine.Input, is written as human_input, unless it is the framework's own (VirtualInput). <see cref="Release"/> gives back only the maps and mouse it switched off.
/// Without <paramref name="locks"/>, in a computer-use session, it only writes human_input, which there is Codex's input (decision 15).
/// </summary>
internal sealed class InputLock(Trace trace, bool locks)
{
    static readonly ControllerType[] Locked = { ControllerType.Keyboard, ControllerType.Joystick };

    readonly HashSet<ControllerMap> switchedOff = new();
    bool mouseSwitchedOff;

    /// <summary>The owner's takeover holds the controls: the maps are given back and the lock waits for <see cref="Resume"/>.</summary>
    bool suspended;

    /// <summary>The lock holds Escape off the pause menu: set while it locks and is not suspended.</summary>
    static bool holdingPause;

    public static void Patch(Harmony harmony)
    {
        var update = AccessTools.DeclaredMethod(typeof(GameplayUI), "Update");
        Plugin.PatchSite(harmony, "keeping Escape from pausing", () => harmony.Patch(update, prefix: new HarmonyMethod(typeof(InputLock), nameof(PauseUpdatePrefix)),
            postfix: new HarmonyMethod(typeof(InputLock), nameof(PauseUpdatePostfix))), update);
    }

    static void PauseUpdatePrefix(out bool __state)
    {
        __state = GameplayUI.AllowPauseKeybind;
        if (holdingPause)
        {
            GameplayUI.AllowPauseKeybind = false;
        }
    }

    static void PauseUpdatePostfix(bool __state) => GameplayUI.AllowPauseKeybind = __state;

    /// <summary>Once per frame, from the plugin's first Update; Rewired and GameplayUI come up during boot.</summary>
    public void Tick()
    {
        // During a takeover every press is the owner's own flying, told by owner_takeover rather than press by press.
        if (Input.anyKeyDown && !suspended && !VirtualInput.AnyDown)
        {
            bool mouse = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
            trace.Event(EventNames.HumanInput, (EventFields.Device, mouse ? EventFields.Mouse : EventFields.Key));
        }

        if (!locks || suspended)
        {
            return;
        }

        holdingPause = true;
        if (ReInput.isReady)
        {
            int before = switchedOff.Count;
            var player = ReInput.players.GetPlayer(0);
            foreach (var type in Locked)
            {
                foreach (var map in player.controllers.maps.GetAllMaps(type))
                {
                    if (map.enabled)
                    {
                        map.enabled = false;
                        switchedOff.Add(map);
                    }
                }
            }

            bool mouseBefore = mouseSwitchedOff;
            var mouse = ReInput.controllers.Mouse;
            if (mouse.enabled)
            {
                mouse.enabled = false;
                mouseSwitchedOff = true;
            }

            if (switchedOff.Count > before || mouseSwitchedOff != mouseBefore)
            {
                trace.Event(EventNames.InputLocked, (EventFields.Maps, switchedOff.Count));
            }
        }
    }

    public void Release()
    {
        if (!locks)
        {
            return;
        }

        foreach (var map in switchedOff)
        {
            map.enabled = true;
        }

        if (mouseSwitchedOff && ReInput.isReady)
        {
            ReInput.controllers.Mouse.enabled = true;
        }

        mouseSwitchedOff = false;

        holdingPause = false;
        trace.Event(EventNames.InputReleased, (EventFields.Maps, switchedOff.Count));
        switchedOff.Clear();
    }

    /// <summary>The owner's takeover: gives the maps back as <see cref="Release"/> does, and holds them off no more until <see cref="Resume"/>.</summary>
    public void Suspend()
    {
        Release();
        suspended = true;
    }

    /// <summary>The owner handed back: the next <see cref="Tick"/> switches the maps off again and writes input_locked.</summary>
    public void Resume() => suspended = false;
}
