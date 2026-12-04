using System.Collections.Generic;
using NoAgenticFramework.Shared;
using Rewired;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Decision 7, for every run and launch session but <c>launch --input</c>: switches off every Keyboard, Mouse and Joystick
/// map on the player's Rewired player (ChatBox's pattern, ChatBox.cs:54-61, widened to joysticks) and holds
/// GameplayUI.AllowPauseKeybind false, which keeps Escape from pausing (GameplayUI.cs:267). Both are re-asserted every frame,
/// since the game turns them back on (ChatBox.cs:72-84, GameplayUI.cs:78 on every scene load). A key or mouse button that still goes down, which a mod's own hotkey could read
/// through UnityEngine.Input, is written as human_input, unless it is the framework's own (VirtualInput). <see cref="Release"/> gives back only the maps it switched off.
/// Without <paramref name="locks"/>, in a computer-use session, it only writes human_input, which there is Codex's input (decision 15).
/// </summary>
internal sealed class InputLock(Trace trace, bool locks)
{
    static readonly ControllerType[] Locked = { ControllerType.Keyboard, ControllerType.Mouse, ControllerType.Joystick };

    readonly HashSet<ControllerMap> switchedOff = new();

    /// <summary>The owner's F7 takeover holds the controls: the maps are given back and the lock waits for <see cref="Resume"/>.</summary>
    bool suspended;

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

        GameplayUI.AllowPauseKeybind = false;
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

            if (switchedOff.Count > before)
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

        GameplayUI.AllowPauseKeybind = true;
        trace.Event(EventNames.InputReleased, (EventFields.Maps, switchedOff.Count));
        switchedOff.Clear();
    }

    /// <summary>The owner's F7 takeover: gives the maps back as <see cref="Release"/> does, and holds them off no more until <see cref="Resume"/>.</summary>
    public void Suspend()
    {
        Release();
        suspended = true;
    }

    /// <summary>The owner handed back: the next <see cref="Tick"/> switches the maps off again and writes input_locked.</summary>
    public void Resume() => suspended = false;
}
