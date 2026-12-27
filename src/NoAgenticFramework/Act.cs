using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.EventSystems;
using Rules = NoAgenticFramework.Shared.ObservationRules;

namespace NoAgenticFramework;

/// <summary>
/// Actions on the world and the run (decision 7). A missile spawn first gives the missile's HQ a track on the target, since
/// an owner-less missile's seeker aims only at what its HQ knows; then SpawnSavedMissile; then the transform's pose is copied
/// onto the Rigidbody, which SpawnSavedMissile leaves at the prefab's pose, so the missile would snap to the floating origin
/// on the next physics step.
/// </summary>
internal static class Act
{
    /// <summary>
    /// <c>act</c>: one action through the calls PlayerControls makes (PilotPlayerState.cs), each refused, with what to
    /// do instead, where the game's own button would do nothing; or a held input on the framework's Rewired controller.
    /// </summary>
    public static Dictionary<string, object?> Controls(Dictionary<string, string> args, HeldButtons held, Action<string> log)
    {
        if (ActRules.ArgsError(args) is { } wrong)
        {
            return Plugin.Refuse("act " + wrong);
        }

        if (args.TryGetValue(CommandArgs.Click, out var clickName))
        {
            return Click(clickName);
        }

        if (args.TryGetValue(CommandArgs.Map, out var mapState))
        {
            return Map(mapState == CommandArgs.Open, args);
        }

        if (!GameManager.GetLocalAircraft(out var ac) || ac.disabled)
        {
            return Plugin.Refuse("no player aircraft: wait for ready, or restart after an eject or a crash");
        }

        if (args.TryGetValue(CommandArgs.Hold, out var holdAction))
        {
            return InputController.Missing.Length > 0 ? Plugin.Refuse($"act hold is disabled: {InputController.Missing} is missing in this game build")
                : args.TryGetValue(CommandArgs.Value, out var axisValue)
                ? held.Input(holdAction, true, float.Parse(axisValue, CultureInfo.InvariantCulture), float.Parse(args[CommandArgs.Seconds], CultureInfo.InvariantCulture))
                : held.Input(holdAction, false, args[CommandArgs.Dir] == CommandArgs.Plus ? 1 : -1, float.Parse(args[CommandArgs.Seconds], CultureInfo.InvariantCulture));
        }

        if (args.TryGetValue(CommandArgs.Damage, out var part))
        {
            return Damage(ac, part, args[CommandArgs.Amount]);
        }

        var (action, value) = args.First();
        return action switch
        {
            CommandArgs.Station => Station(ac, value),
            CommandArgs.Target => Target(value),
            CommandArgs.Gear => Gear(ac, value),
            CommandArgs.Eject => Eject(ac, value),
            CommandArgs.Fire => Fire(ac, value, held),
            CommandArgs.Service => Service(ac),
            CommandArgs.Rearm => Rearm(ac, value, log),
            _ => Countermeasures(ac, action, value, held),
        };
    }

    static Dictionary<string, object?> Service(Aircraft ac)
    {
        if (!ac.IsServer) return Plugin.Refuse("act service requires single player or the host");
        var hq = ac.NetworkHQ;
        if (hq == null || !hq.AnyNearAirbase(ac.transform.position, out _))
            return Plugin.Refuse("act service needs a nearby friendly airbase");
        if (hq.RearmMissionController == null || !hq.RearmMissionController.TryGetRearmer(ac, out var supplier) || supplier == null)
            return Plugin.Refuse("park in range of a supplier with capacity before act service");

        // The supplier handles the cost and RPC even when it supplies no rounds.
        return Plugin.Ok((ReplyFields.RoundsSupplied, supplier.ProcessRearmRequest(ac, out _)));
    }

    /// <summary>
    /// A pointer at the centre of the named active UI graphic, or at <paramref name="anchor"/> fractions of its rect, and what
    /// a raycast there hits. <paramref name="arg"/> names the argument in a refusal.
    /// </summary>
    internal static string? Aim(string arg, string name, out PointerEventData pointer, out List<RaycastResult> hits, (float X, float Y)? anchor = null)
    {
        pointer = null!;
        hits = new List<RaycastResult>();
        var events = EventSystem.current;
        if (events == null)
        {
            return "the game has no EventSystem yet: wait for ready";
        }

        var (named, nth) = InputRules.NthGraphic(name);
        var graphics = InputRules.WholePathFirst(named, UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Graphic>(FindObjectsSortMode.InstanceID)
            .Where(g => InputRules.NamesGraphic(named, g.name, () => UiReadback.PathOf(g.transform)) && g.enabled && g.gameObject.activeInHierarchy && g.canvas != null).ToList(),
            g => UiReadback.PathOf(g.transform));
        if (graphics.Count == 0)
        {
            return $"{arg}={name}: no active UI graphic has that name (call ui lists them)";
        }

        if (nth is { } n)
        {
            if (n > graphics.Count)
            {
                return $"{arg}={name}: {graphics.Count} active UI graphic{(graphics.Count == 1 ? " has" : "s have")} the name {named}";
            }

            graphics = new List<UnityEngine.UI.Graphic> { InputRules.InHierarchyOrder(graphics, g => SiblingIndices(g.transform))[n - 1] };
        }

        // Of several graphics with the name, the first that a raycast at the aim point reaches, so a hidden or covered one is
        // passed over for the one a person could click; with none, the first, clicking what covers it as a person's click would.
        foreach (var graphic in graphics)
        {
            var root = graphic.canvas.rootCanvas;
            var camera = root.renderMode == RenderMode.WorldSpace && root.worldCamera == null ? Camera.main : root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            var corners = new Vector3[4];
            graphic.rectTransform.GetWorldCorners(corners);
            var point = anchor is { } xy ? corners[0] + (corners[3] - corners[0]) * xy.X + (corners[1] - corners[0]) * xy.Y
                : (corners[0] + corners[2]) / 2f;
            var candidate = new PointerEventData(events)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, point), button = PointerEventData.InputButton.Left, clickCount = 1,
            };
            var candidateHits = new List<RaycastResult>();
            events.RaycastAll(candidate, candidateHits);
            if (pointer == null || candidateHits.Count > 0 && candidateHits[0].gameObject.transform.IsChildOf(graphic.transform))
            {
                pointer = candidate;
                hits = candidateHits;
            }

            if (hits.Count > 0 && hits[0].gameObject.transform.IsChildOf(graphic.transform))
            {
                break;
            }
        }

        return null;
    }

    /// <summary>A transform's place in the Hierarchy window: its scene's in load order (DontDestroyOnLoad, unlisted, last), then its sibling indices from the root down.</summary>
    static List<int> SiblingIndices(Transform t)
    {
        if (t.parent != null)
        {
            var indices = SiblingIndices(t.parent);
            indices.Add(t.GetSiblingIndex());
            return indices;
        }

        int scene = 0;
        while (scene < UnityEngine.SceneManagement.SceneManager.sceneCount && UnityEngine.SceneManagement.SceneManager.GetSceneAt(scene) != t.gameObject.scene)
        {
            scene++;
        }

        return new List<int> { scene, t.GetSiblingIndex() };
    }

    /// <summary>
    /// <c>click=&lt;name&gt;</c>: a left click at the centre of the active UI graphic of that GameObject name, sent through
    /// the EventSystem as its input module sends a mouse click, so it works minimized and without the foreground. Game code
    /// that reads the real cursor instead (Input.mousePosition: a unit's map icon through IsCursorInMapRectangle, map
    /// panning, waypoints) does not see it.
    /// </summary>
    static Dictionary<string, object?> Click(string name)
    {
        if (Aim(CommandArgs.Click, name, out var pointer, out var hits) is { } refused)
        {
            return Plugin.Refuse(refused);
        }

        if (hits.Count == 0)
        {
            return Plugin.Refuse($"click={name}: nothing takes a click at its centre ({pointer.position.x:0}, {pointer.position.y:0})");
        }

        // As the game's input module sends a mouse click (StandaloneInputModule.ProcessMousePress): a click only on release over
        // the object that took the press, while a handler has left the press eligible for one.
        var events = EventSystem.current;
        var hit = hits[0].gameObject;
        pointer.pointerCurrentRaycast = pointer.pointerPressRaycast = hits[0];
        pointer.pressPosition = pointer.position;
        pointer.eligibleForClick = true;
        pointer.rawPointerPress = hit;
        pointer.pointerEnter = hit;
        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerEnterHandler);
        if (ExecuteEvents.GetEventHandler<ISelectHandler>(hit) != events.currentSelectedGameObject)
        {
            events.SetSelectedGameObject(null, pointer);
        }

        pointer.pointerPress = ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerDownHandler) ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
        if (pointer.pointerPress != null)
        {
            ExecuteEvents.Execute(pointer.pointerPress, pointer, ExecuteEvents.pointerUpHandler);
        }

        var clicked = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
        bool fired = clicked != null && clicked == pointer.pointerPress && pointer.eligibleForClick;
        if (fired)
        {
            ExecuteEvents.Execute(clicked, pointer, ExecuteEvents.pointerClickHandler);
        }

        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerExitHandler);
        return Plugin.Ok(("hit", hit.name), ("clicked", fired ? clicked!.name : null));
    }

    /// <summary>
    /// <c>map=open|close</c>: the Map key's own calls (ExtraUiInput.Update), DynamicMap.Maximize or Minimize, refused where the
    /// key would do nothing: the scoreboard open, or the map not allowed to open (DynamicMap.AllowedToOpen). <c>center=</c>
    /// sets the player's own pan, since the map stops following the camera once it is panned, and SetMapTarget's glide to a
    /// place runs on sim time, so it never arrives in a frozen scene.
    /// </summary>
    static Dictionary<string, object?> Map(bool open, Dictionary<string, string> args)
    {
        var map = SceneSingleton<DynamicMap>.i;
        if (map == null)
        {
            return Plugin.Refuse("the game's map isn't up yet: wait for ready");
        }

        if (NuclearOption.UI.LeaderboardMenu.IsOpen())
        {
            return Plugin.Refuse("the scoreboard is open, where the Map key does nothing");
        }

        if (args.TryGetValue(CommandArgs.Zoom, out var zoom) && InputController.StillRolling is { } rolling)
        {
            return Plugin.Refuse($"zoom={zoom}: {rolling}");
        }

        Vector2? centre = null;
        if (args.TryGetValue(CommandArgs.Center, out var center))
        {
            if (MapPanMissing.Length > 0)
            {
                return Plugin.Refuse($"act map center is disabled: {MapPanMissing} is missing in this game build");
            }

            string name = InputRules.MapIconUnit(center)!;
            var unit = name == CommandArgs.Own ? (GameManager.GetLocalAircraft(out var own) ? own : null) : GameAi.LiveUnit(name);
            if (unit == null || unit.disabled)
            {
                return Plugin.Refuse($"center={center}: {name} is not a live unit's UniqueName (own is the player)");
            }

            // The icon's own place, which for an enemy is the last one the player's side tracked. It stands still while the map is hidden.
            if (DynamicMap.TryGetMapIcon(unit, out var icon))
            {
                icon.UpdateIcon(map.mapScaleMaximized / map.mapDimension, 1f / map.mapImage.transform.localScale.x, map.mapImage.transform, true);
            }

            if (icon == null || !icon.gameObject.activeSelf || !icon.iconImage.enabled)
            {
                return Plugin.Refuse($"center={center}: {name} has no icon on the player's map");
            }

            Vector2 place = icon.iconImage.transform.localPosition;
            if (Mathf.Max(Mathf.Abs(place.x), Mathf.Abs(place.y)) > map.mapScaleMaximized)
            {
                return Plugin.Refuse($"center={center}: {name} is farther off the map than the game pans it");
            }

            centre = place;
        }

        if (open)
        {
            map.Maximize();
        }
        else
        {
            map.Minimize();
        }

        if (DynamicMap.mapMaximized != open)
        {
            return Plugin.Refuse($"the map stayed {(open ? "closed" : "open")}: the game doesn't allow it to open now");
        }

        if (centre is { } at)
        {
            AccessTools.FieldRefAccess<DynamicMap, bool>("isJumping")(map) = false;
            AccessTools.FieldRefAccess<DynamicMap, Vector2>("positionOffset")(map) = at - AccessTools.FieldRefAccess<DynamicMap, Vector2>("stationaryOffset")(map);
        }

        if (zoom != null)
        {
            map.SetZoomLevel(float.Parse(zoom, CultureInfo.InvariantCulture));
        }

        if (args.Count > 1)
        {
            // The game refreshes a fifth of the icons a frame and the airbases ten times a second, so a shot taken at once would mix
            // old places and sizes with new ones. Maximize leaves the map turned to the player's heading until its next Update.
            map.mapImage.transform.localEulerAngles = Vector3.zero;
            foreach (var icon in map.mapIcons)
            {
                icon.UpdateIcon(map.mapDisplayFactor, 1f / map.mapImage.transform.localScale.x, map.mapImage.transform, true);
            }

            map.mapLastUpdated = 0f;
        }

        return Plugin.Ok();
    }

    static readonly string MapPanMissing = Fly.MissingField(typeof(DynamicMap), "positionOffset") ?? Fly.MissingField(typeof(DynamicMap), "stationaryOffset")
        ?? Fly.MissingField(typeof(DynamicMap), "isJumping") ?? "";

    internal static Dictionary<string, object?> Damage(Aircraft ac, string name, string amount)
    {
        var parts = ac.GetAllParts().Where(p => p != null && !p.IsDetached()).ToList();
        var selected = parts.Where(p => name == "all" || p.name == name).ToList();
        if (!ac.IsServer || selected.Count == 0)
        {
            return Plugin.Refuse($"damage={name} needs a server-owned attached part: use {string.Join(", ", parts.Select(p => p.name).Distinct())}, or all");
        }

        float hp = float.Parse(amount, CultureInfo.InvariantCulture) * 100f;
        foreach (var part in selected)
        {
            var armor = part.GetArmorProperties();
            // Thermal damage follows the hit path, including fuel ignition and network damage effects.
            if (hp > 0) part.TakeDamage(0f, 0f, 1f, armor.fireArmor + hp * Mathf.Max(armor.fireTolerance, 0.01f), 0f, PersistentID.None);
        }

        return Plugin.Ok(("parts", selected.Select(p => p.name).ToArray()));
    }

    /// <summary>The Next and Previous Weapon path (WeaponManager.cs): Aircraft.SetActiveStation, then the HUD.</summary>
    static Dictionary<string, object?> Station(Aircraft ac, string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int i) || i >= ac.weaponStations.Count)
        {
            return Plugin.Refuse($"station={value} is not a station of this {ac.definition.jsonKey} (stations: {Stations(ac)})");
        }

        ac.SetActiveStation((byte)i);
        SceneSingleton<CombatHUD>.i.ShowWeaponStation(ac.weaponStations[i]);
        return Plugin.Ok();
    }

    static Dictionary<string, object?> Rearm(Aircraft ac, string value, Action<string> log)
    {
        if (value != "true") return Plugin.Refuse($"rearm={value}: use rearm=true");
        if (GameManager.gameState != GameState.SinglePlayer) return Plugin.Refuse("act rearm requires offline single player");
        var station = ac.weaponManager.currentWeaponStation;
        if (station == null || station.Weapons.Count == 0)
            return Plugin.Refuse($"no weapon station is selected: act station=<i> first (stations: {Stations(ac)})");

        int before = station.GetAmmoTotal();
        int missing = station.FullAmmo - before;
        var inactive = station.Weapons.Where(w => !w.gameObject.activeSelf).ToArray();
        if (missing > 0) station.Rearm(missing);
        int count = station.GetAmmoTotal() - before;
        int reused = inactive.Count(w => w != null && w.gameObject.activeInHierarchy && station.Weapons.Contains(w));
        log($"Rearmed station {station.Number}: count={count}, reactivated={reused}");
        return Plugin.Ok((ReplyFields.Count, count));
    }

    internal static string Stations(Aircraft ac) => ac.weaponStations.Count == 0 ? "none"
        : string.Join(", ", ac.weaponStations.Select(s => $"{s.Number} {s.WeaponInfo.weaponName}{(MissileType(s.WeaponInfo) is { } key ? $" ({key})" : "")} x{s.Ammo}"));

    /// <summary>The jsonKey of the missile a weapon launches, the type own_launch and missile_end carry; null for a gun or cargo.</summary>
    internal static string? MissileType(WeaponInfo? info)
    {
        var missile = info != null && info.weaponPrefab != null ? info.weaponPrefab.GetComponent<Missile>() : null;
        return missile != null ? missile.definition.jsonKey : null;
    }

    /// <summary>
    /// The HUD's own selection, CombatHUD.SelectUnit after DeselectAll, so the units are the whole target list. SelectUnit takes
    /// only a unit with a HUD marker: one the player's HQ knows, or any unit with no HQ, which has a
    /// marker from its spawn (UnitRegistry.cs).
    /// </summary>
    static Dictionary<string, object?> Target(string value)
    {
        if (CommandArgs.ParseActTargets(value, out var names, out var kind) is { } wrong)
        {
            return Plugin.Refuse(wrong);
        }

        var hud = SceneSingleton<CombatHUD>.i;
        var targets = new List<Unit>();
        if (kind is not null)
        {
            targets.AddRange(UnitRegistry.allUnits.Where(unit => unit != null && !unit.disabled && hud.MarkerExists(unit)
                && (kind switch { "missiles" => unit is Missile, "aircraft" => unit is Aircraft, "vehicles" => unit is GroundVehicle,
                    "ships" => unit is Ship, _ => true })));
            if (targets.Count == 0)
            {
                return Plugin.Refuse($"target={value} has no live units with HUD markers: wait for the player's HQ to spot them");
            }
        }
        else
        {
            foreach (var name in names)
            {
                var unit = GameAi.LiveUnit(name);
                if (unit == null)
                {
                    return Plugin.Refuse($"target={name} is not a live unit's UniqueName; contacts lists the units the player's HQ knows");
                }

                if (!hud.MarkerExists(unit))
                {
                    return Plugin.Refuse($"target={name} has no HUD marker: the player's HQ hasn't spotted it yet; wait for contacts.{name}");
                }

                targets.Add(unit);
            }
        }

        hud.DeselectAll();
        // SelectUnit inserts at the front of the weapon target list.
        for (int i = targets.Count - 1; i >= 0; i--)
        {
            hud.SelectUnit(targets[i]);
        }

        return Plugin.Ok();
    }

    /// <summary>The Gear button (PilotPlayerState.cs): only in the air, and only from locked up or locked down.</summary>
    static Dictionary<string, object?> Gear(Aircraft ac, string value)
    {
        if (value is not (CommandArgs.Up or CommandArgs.Down))
        {
            return Plugin.Refuse($"gear={value}: use gear=up or gear=down");
        }

        var want = value == CommandArgs.Down ? LandingGear.GearState.LockedExtended : LandingGear.GearState.LockedRetracted;
        string now = Rules.GearWord(ac.gearState.ToString());
        return ac.radarAlt <= 0.2f ? Plugin.Refuse("the gear moves only in the air, as the game's own gear button")
            : ac.gearState == want ? Plugin.Refuse($"the gear is already {value}")
            : ac.gearState is not (LandingGear.GearState.LockedExtended or LandingGear.GearState.LockedRetracted)
                ? Plugin.Refuse($"the gear is {now}: wait for own.gear to read up or down")
            : SetGear(ac, value == CommandArgs.Down);
    }

    static Dictionary<string, object?> SetGear(Aircraft ac, bool down)
    {
        ac.SetGear(deployed: down);
        return Plugin.Ok();
    }

    /// <summary>
    /// The Eject button (PilotPlayerState.cs): StartEjectionSequence, and the pilot parked when landed. A game AI state
    /// flying the player's jet gives the pilot back first, so the eject is the player's own and goes through.
    /// </summary>
    static Dictionary<string, object?> Eject(Aircraft ac, string value)
    {
        if (value != "true")
        {
            return Plugin.Refuse($"eject={value}: use eject=true");
        }

        Fly.Release("act eject");
        var pilot = ac.pilots[0];
        ac.StartEjectionSequence();
        if (ac.IsLanded())
        {
            pilot.SwitchState(pilot.parkedState);
        }

        return Plugin.Ok();
    }

    /// <summary>
    /// The Fire button held: Pilot.Fire every frame for that many sim seconds, through WeaponManager.Fire, which fires a
    /// missile station once per fire interval. Refused where Fire would do nothing, and for a guided missile with an empty
    /// target list, which the game would launch unguided at a point 50 km ahead. A target with no HQ gets a fresh track from
    /// the player's HQ first: no radar ever sees such a unit, and an IR seeker drops a target its HQ has no position for
    /// (IRSeeker.cs).
    /// </summary>
    static Dictionary<string, object?> Fire(Aircraft ac, string value, HeldButtons held)
    {
        var station = ac.weaponManager.currentWeaponStation;
        if (station == null || station.WeaponInfo == null)
        {
            return Plugin.Refuse($"no weapon station is selected: act station=<i> first (stations: {Stations(ac)})");
        }

        if (CannotFire(ac, station) is { } cannot)
        {
            return Plugin.Refuse(cannot);
        }

        var info = station.WeaponInfo;
        if (LaunchesUnguided(info, ac.weaponManager))
        {
            return Plugin.Refuse(ActRules.NoTargetError(info.weaponName));
        }

        foreach (var target in ac.weaponManager.GetTargetList())
        {
            if (target != null && target.NetworkHQ == null)
            {
                ac.NetworkHQ.CmdUpdateTrackingInfo(target.persistentID);
            }
        }

        held.Fire(station, float.Parse(value, CultureInfo.InvariantCulture));
        return Plugin.Ok();
    }

    /// <summary>
    /// Why the game would not fire the station now (WeaponManager.cs, WeaponStation.cs): a gear or ground safety, or
    /// no ammo; null when it would. act fire and analyze refuse with these words.
    /// </summary>
    internal static string? CannotFire(Aircraft ac, WeaponStation station, string? unitName = null)
    {
        string weapon = station.WeaponInfo.weaponName;
        return station.SafetyIsOn(ac) ? (ac.radarAlt < 0.5f ? $"{weapon} has a ground safety and the aircraft is on the ground"
                : $"{weapon} has a gear safety and the gear isn't up: " + (unitName == null ? "act gear=up first" : $"ai path={unitName} points=x,z,alt_m retracts airborne gear first"))
            : station.Ammo <= 0 ? $"{weapon} is out of ammo: {(unitName == null ? "act station=<i>" : $"ai unit={unitName} fire=<s> target=<name> station=<i>")} (stations: {Stations(ac)})"
            : null;
    }

    /// <summary>A guided missile with an empty target list, which WeaponManager.Fire launches unguided 50 km ahead; the act refuses it and a hold ends on it.</summary>
    internal static bool LaunchesUnguided(WeaponInfo info, WeaponManager weapons) =>
        info.missile && !info.boresight && !info.laserGuided && weapons.GetTargetList().Count == 0;

    /// <summary>
    /// The Countermeasures button held, after Next Countermeasure presses select the station; only in the air, as the game's
    /// own button. Each jammer Fire lasts 0.1 s (RadarJammer.cs). The trigger is held with none left too, as a player can, so
    /// a check can show that release stops when they run out.
    /// </summary>
    internal static Dictionary<string, object?> Countermeasures(Aircraft ac, string action, string value, HeldButtons held)
    {
        if (ac.radarAlt <= 0.2f)
        {
            return Plugin.Refuse($"{action} release only in the air, as the game's own countermeasures button");
        }

        var manager = ac.countermeasureManager;
        if (manager.activeIndex is null)
        {
            manager.NextCountermeasure();
        }

        var carried = new List<string>();
        while (manager.GetActiveCountermeasure() is { } active && !carried.Contains(active.displayName))
        {
            if (action switch { CommandArgs.Flares => active is FlareEjector, CommandArgs.Chaff => active is ChaffEjector, _ => active is RadarJammer })
            {
                held.Countermeasure(manager.activeIndex!.Value, float.Parse(value, CultureInfo.InvariantCulture));
                return Plugin.Ok();
            }

            carried.Add(active.displayName);
            manager.NextCountermeasure();
        }

        return Plugin.Refuse($"this {ac.definition.jsonKey} carries no {action} (it carries: {(carried.Count > 0 ? string.Join(", ", carried) : "no countermeasures")})");
    }

    /// <summary>
    /// <see cref="CommandNames.Spawn"/>, in the level heading frame so a pitched or banked aircraft still has it where it was
    /// asked for.
    /// </summary>
    public static Dictionary<string, object?> Spawn(Dictionary<string, string> args, Observation observation)
    {
        if (ActRules.PoseError(args) is { } poseError) return Plugin.Refuse(poseError);
        args.TryGetValue(CommandArgs.Kind, out var kind);
        if (kind is null || !CommandArgs.SpawnKinds.Contains(kind))
        {
            return Plugin.Refuse($"kind={kind} can't be spawned: use kind={string.Join("|", CommandArgs.SpawnKinds)}");
        }

        if (args.TryGetValue(CommandArgs.NearestSea, out var nearestSea)
            && (kind != CommandArgs.KindShip || nearestSea is not ("true" or "false")))
            return Plugin.Refuse("nearest_sea takes true or false for kind=ship; leave it out for other kinds");

        if (args.TryGetValue(CommandArgs.AirDefence, out var airDefence)
            && (kind != CommandArgs.KindShip || airDefence is not ("true" or "false")))
            return Plugin.Refuse("air_defence takes true or false for kind=ship; leave it out for other kinds");
        if (airDefence == "false" && GameAi.AirDefenceMissing.Length > 0)
            return Plugin.Refuse($"air_defence=false is unavailable: {GameAi.AirDefenceMissing} is missing in this game build");

        if (args.TryGetValue(CommandArgs.HoldFire, out var holdFire)
            && (AiRules.HoldFireError(holdFire) is { } || kind != CommandArgs.KindAircraft || GameAi.Missing.Length > 0))
        {
            return Plugin.Refuse("hold_fire takes true or false on an AI aircraft with ai available; leave it out for other spawn kinds");
        }

        if (args.ContainsKey(CommandArgs.Livery) && kind != CommandArgs.KindAircraft)
        {
            return Plugin.Refuse($"{CommandArgs.Livery} paints an aircraft; leave it out for kind={kind}");
        }

        if (!GameManager.GetLocalAircraft(out var own) || own.disabled)
        {
            return Plugin.Refuse("no player aircraft to place it from: wait for ready, or restart after an eject or a crash");
        }

        args.TryGetValue(CommandArgs.Type, out var type);
        var definition = type is not null && Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(type, out var found) && OfKind(found, kind) ? found : null;
        if (definition == null)
        {
            return Plugin.Refuse($"type={type} is not a {kind}; catalog kind={kind} lists them");
        }

        // A missile guides only for a faction's HQ, and the game's missile code reads an aircraft target's HQ (MissileWarning.cs,
        // ARHSeeker.cs), so both need a faction; a vehicle or ship without one is inert, with no HQ to fight for.
        args.TryGetValue(CommandArgs.Faction, out var faction);
        var hq = string.IsNullOrEmpty(faction) ? null : FactionRegistry.HqFromName(faction);
        bool inertAllowed = kind is CommandArgs.KindVehicle or CommandArgs.KindShip;
        if (hq == null && (!inertAllowed || !string.IsNullOrEmpty(faction)))
        {
            return Plugin.Refuse($"faction={faction} has no HQ in this mission (factions: {string.Join(", ", FactionRegistry.GetAllHQs().Select(h => h.faction.factionName))})"
                + (inertAllowed ? "; leave faction out for an inert unit" : ""));
        }

        if (ActRules.SpawnArgsError(kind, args) is { } argsError) return Plugin.Refuse(argsError);
        float back = 0, left = 0, down = 0, speed = 0;
        Number(args, CommandArgs.BackM, ref back);
        Number(args, CommandArgs.LeftM, ref left);
        Number(args, CommandArgs.DownM, ref down);
        Number(args, CommandArgs.SpeedMps, ref speed);
        float? supplyKg = null;
        if (args.ContainsKey(CommandArgs.SupplyKg))
        {
            if (!definition!.unitPrefab.TryGetComponent<Rearmer>(out var store))
            {
                var suppliers = Encyclopedia.Lookup!.Values.Where(d => OfKind(d, kind) && d.unitPrefab != null && d.unitPrefab.TryGetComponent<Rearmer>(out _)).Select(d => d.jsonKey);
                return Plugin.Refuse($"{type} has no ammunition store for {CommandArgs.SupplyKg} (a {kind} with one: {string.Join(", ", suppliers.DefaultIfEmpty("none"))})");
            }

            float kg = 0;
            Number(args, CommandArgs.SupplyKg, ref kg);
            if (kg > store.Capacity) return Plugin.Refuse($"{CommandArgs.SupplyKg}={kg} is more than {type}'s full store, {store.Capacity} kg");
            supplyKg = kg;
        }

        Vector3 forward = own.transform.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        var at = own.GlobalPosition() - forward * back - right * left - Vector3.up * down;
        float heading = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, pitch = 0;
        Number(args, CommandArgs.HdgDeg, ref heading);
        Number(args, CommandArgs.PitchDeg, ref pitch);
        forward = Quaternion.Euler(-pitch, heading, 0f) * Vector3.forward;
        string name = args.TryGetValue(CommandArgs.Name, out var given) ? given : "";
        return kind == CommandArgs.KindMissile ? SpawnMissile(args, (MissileDefinition)definition!, hq!, own, at, forward, speed, name, observation)
            : SpawnUnit(kind, definition!, hq, own, at, forward, speed, name, args.TryGetValue(CommandArgs.HoldFire, out var hold) && hold == "true",
                args.TryGetValue(CommandArgs.Livery, out var livery) ? livery : null, nearestSea == "true", airDefence == "false", supplyKg);
    }

    /// <summary>
    /// A missile aimed at its target, or with <see cref="CommandArgs.NoTarget"/> flying <paramref name="forward"/> with none:
    /// SpawnSavedMissile leaves a missile given an empty target name untargeted (Spawner.cs).
    /// </summary>
    static Dictionary<string, object?> SpawnMissile(Dictionary<string, string> args, MissileDefinition missile, FactionHQ hq, Aircraft own, GlobalPosition at, Vector3 forward,
        float speed, string name, Observation observation)
    {
        string guideUniqueName = "";
        if (args.TryGetValue(CommandArgs.Guide, out var guideName))
        {
            var guide = UnitRegistry.allUnits.Find(u => u.UniqueName == guideName);
            if (guide == null || guide.disabled || string.IsNullOrEmpty(guide.UniqueName) || guide.radar is not Radar)
            {
                return Plugin.Refuse($"guide={guideName} is not a live unit with a radar (spawn one, such as kind=vehicle type=HLT-R, and name it)");
            }

            guideUniqueName = guide.UniqueName;
        }

        string targetName = args.TryGetValue(CommandArgs.Target, out var named) ? named : CommandArgs.Own;
        Vector3 aim = forward;
        string targetUniqueName = "";
        if (targetName != CommandArgs.NoTarget)
        {
            var target = targetName == CommandArgs.Own ? own : UnitRegistry.allUnits.Find(u => u.UniqueName == targetName);
            if (target == null || target.disabled || string.IsNullOrEmpty(target.UniqueName))
            {
                return Plugin.Refuse($"target={targetName} is not a live unit with a UniqueName (own is the player, {CommandArgs.NoTarget} flies the player's heading untargeted)");
            }

            aim = (target.GlobalPosition() - at).normalized;
            targetUniqueName = target.UniqueName;
            hq.CmdUpdateTrackingInfo(target.persistentID);
        }

        var spawned = NetworkSceneSingleton<Spawner>.i.SpawnSavedMissile(missile.unitPrefab, at, Quaternion.LookRotation(aim), hq, targetUniqueName, guideUniqueName, speed, name);
        spawned.rb.position = spawned.transform.position;
        spawned.rb.rotation = spawned.transform.rotation;
        observation.Watch(spawned, name);

        return Plugin.Ok(
            (ReplyFields.Id, spawned.persistentID.Id),
            (ReplyFields.Name, name),
            (ReplyFields.RangeM, Math.Round(FastMath.Distance(at, own.GlobalPosition()), 1)));
    }

    /// <summary>
    /// An aircraft, vehicle or ship through SpawnSavedUnit (Spawner.cs), the route a mission's own units take, which
    /// registers its name as a mission UniqueName. Ground and sea are told apart by a cast straight down onto the statics, as
    /// the radar altimeter does.
    /// </summary>
    static Dictionary<string, object?> SpawnUnit(string kind, UnitDefinition definition, FactionHQ? hq, Aircraft own, GlobalPosition at, Vector3 forward, float speed, string name, bool holdFire, string? livery, bool nearestSea, bool airDefenceOff, float? supplyKg)
    {
        // The game's name registry keeps a dead unit's name, and keeps the first unit under a name (UnitRegistry.cs), so
        // a reused name would have truth.units read the dead one; own already means the player.
        if (name.Length > 0 && (name == CommandArgs.Own || UnitRegistry.TryGetUnit(name, out _, includeDestroyed: true)))
        {
            return Plugin.Refuse(name == CommandArgs.Own ? $"name={name} means the player; pick another" : $"name={name} is already a unit's UniqueName in this mission");
        }

        SavedUnit saved;
        if (kind == CommandArgs.KindAircraft)
        {
            var aircraftSaved = new SavedAircraft(name) { startingSpeed = speed };
            if (livery is not null)
            {
                // A built-in livery is its index in the aircraft's list, the key the mission editor saves (AircraftOptions.cs).
                var liveries = ((AircraftDefinition)definition).aircraftParameters.liveries;
                int index = liveries.FindIndex(l => l.name == livery);
                if (index < 0)
                {
                    return Plugin.Refuse($"{definition.jsonKey} has no livery {livery} (it has: {string.Join(", ", liveries.Select(l => l.name))})");
                }
                aircraftSaved.liveryKey = new LiveryKey(index);
            }
            saved = aircraftSaved;
        }
        else if (nearestSea)
        {
            var local = at.ToLocalPosition();
            if (!float.IsFinite(local.x) || !float.IsFinite(local.z))
                return Plugin.Refuse("nearest_sea needs finite back_m and left_m offsets");
            local.y = Datum.LocalSeaY;
            bool IsSea(float x, float z) => !PathfindingAgent.RaycastTerrain(local + new Vector3(x, 0, z), out var hit) || hit.point.y < local.y;
            if (ActRules.NearestSea(IsSea) is not { } offset)
                return Plugin.Refuse($"nearest_sea found no sea at the points checked within {ActRules.SeaSearchLimitM} m: move the ship with back_m and left_m");

            at = (local + new Vector3(offset.X, 0, offset.Z)).ToGlobalPosition();
            saved = new SavedShip(name) { holdPosition = true };
        }
        else
        {
            var local = at.ToLocalPosition();
            bool land = Physics.Raycast(new Vector3(local.x, local.y + 10000f, local.z), Vector3.down, out var hit, 30000f, PhysicsLayers.StaticsMask) && hit.point.y > Datum.LocalSeaY;
            if (land != (kind == CommandArgs.KindVehicle))
            {
                return Plugin.Refuse($"{(land ? "land" : "the sea")} is there, and a {kind} needs {(land ? "the sea" : "land")}: move it with {CommandArgs.BackM} and {CommandArgs.LeftM}");
            }

            at = (land ? hit.point : new Vector3(local.x, Datum.LocalSeaY, local.z)).ToGlobalPosition();
            saved = land ? new SavedVehicle(name) { holdPosition = true } : new SavedShip(name) { holdPosition = true };
        }

        saved.type = definition.jsonKey;
        saved.faction = hq != null ? hq.faction.factionName : "";
        saved.globalPosition = at;
        saved.rotation = Quaternion.LookRotation(forward);
        NetworkSceneSingleton<Spawner>.i.SpawnSavedUnit(saved);
        if (saved.Unit == null)
        {
            return Plugin.Refuse($"the game didn't spawn the {kind} (see LogOutput.log)");
        }
        if (saved.Unit is Aircraft aircraft) GameAi.HoldFire(aircraft, holdFire);
        if (saved.Unit is Ship ship)
        {
            var body = ship.rb;
            body.position = ship.transform.position;
            body.rotation = ship.transform.rotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            var position = body.position;
            if (ActRules.ShipSpawnError(Vector3.Distance(position, at.ToLocalPosition()), body.linearVelocity.magnitude, body.angularVelocity.magnitude) is { } error)
                return Plugin.Refuse(error);
            at = position.ToGlobalPosition();
            if (airDefenceOff) GameAi.AirDefenceOff(ship);
        }
        if (supplyKg is { } left) saved.Unit.RpcUpdateRearmerCapacity(left); // the game's own call after a rearm, so a group's clients see it too

        return Plugin.Ok(
            (ReplyFields.Id, saved.Unit.persistentID.Id),
            (ReplyFields.Name, saved.Unit.UniqueName),
            (ReplyFields.RangeM, Math.Round(FastMath.Distance(at, own.GlobalPosition()), 1)));
    }

    /// <summary>
    /// <c>config</c>: reads a loaded plugin's setting, or sets it through ConfigEntryBase.BoxedValue, which raises the
    /// entry's SettingChanged as an edit in the Configuration Manager does. BepInEx saves a set value into the plugin's
    /// config: the run's own copy in clean and mirror, the install's in live, which the runner restores (or deletes, when the
    /// run created it) afterwards.
    /// </summary>
    public static Dictionary<string, object?> Config(Dictionary<string, string> args, Trace trace)
    {
        args.TryGetValue(CommandArgs.DryRun, out var dryRun);
        if (dryRun is not (null or "true" or "false"))
        {
            return Plugin.Refuse($"dry_run={dryRun} needs true or false");
        }

        args.TryGetValue(CommandArgs.Guid, out var guid);
        if (guid is null || !Chainloader.PluginInfos.TryGetValue(guid, out var info) || info.Instance == null)
        {
            return Plugin.Refuse($"guid={guid} is not a loaded plugin (loaded: {string.Join(", ", Chainloader.PluginInfos.Keys.OrderBy(k => k, StringComparer.Ordinal))})");
        }

        var file = info.Instance.Config;
        args.TryGetValue(CommandArgs.Section, out var section);
        args.TryGetValue(CommandArgs.Key, out var key);
        var definition = file.Keys.FirstOrDefault(d => d.Section == section && d.Key == key);
        if (definition == null)
        {
            return Plugin.Refuse($"{guid} has no setting section={section} key={key} (settings: {string.Join(", ", file.Keys.Select(d => d.Section + "/" + d.Key))})");
        }

        var entry = file[definition];
        var reply = Plugin.Ok();
        reply[ReplyFields.Type] = entry.SettingType.Name;
        if (args.TryGetValue(CommandArgs.Value, out var value))
        {
            object converted;
            try
            {
                converted = TomlTypeConverter.ConvertToValue(value, entry.SettingType);
            }
            catch (Exception e)
            {
                return Plugin.Refuse($"value={value} is not a {entry.SettingType.Name}: {e.Message}");
            }

            if (dryRun == "true")
            {
                reply[ReplyFields.Value] = TomlTypeConverter.ConvertToString(converted, entry.SettingType);
                return reply;
            }

            entry.BoxedValue = converted;
            trace.Event(EventNames.ConfigSet, (CommandArgs.Guid, guid), (CommandArgs.Section, definition.Section), (CommandArgs.Key, definition.Key),
                (CommandArgs.Value, entry.GetSerializedValue()));
        }

        reply[ReplyFields.Value] = entry.GetSerializedValue();
        return reply;
    }

    /// <summary>Configuration Manager's plugin GUID, the same in every release.</summary>
    const string ConfigManagerGuid = "com.bepis.bepinex.configurationmanager";

    /// <summary>
    /// <c>config_menu</c>: opens or closes Configuration Manager's window through its own public properties, found by
    /// reflection so the framework takes no dependency on it. <c>search</c> is set after DisplayingWindow, whose opening
    /// builds the list it filters.
    /// </summary>
    public static Dictionary<string, object?> ConfigMenu(Dictionary<string, string> args)
    {
        if (CommandArgs.ConfigMenuArgsError(args) is { } wrong)
        {
            return Plugin.Refuse($"{CommandNames.ConfigMenu} {wrong}");
        }

        if (!Chainloader.PluginInfos.TryGetValue(ConfigManagerGuid, out var info) || info.Instance == null)
        {
            return Plugin.Refuse($"Configuration Manager ({ConfigManagerGuid}) is not loaded: add its build folder to the scenario's plugins, or enable it in the install for mirror");
        }

        var type = info.Instance.GetType();
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        if (type.GetProperty("DisplayingWindow", Members) is not { CanWrite: true } window)
        {
            return Plugin.Refuse($"Configuration Manager {info.Metadata.Version} has no settable DisplayingWindow");
        }

        var search = type.GetProperty("SearchString", Members);
        bool searching = args.TryGetValue(CommandArgs.Search, out var text);
        if (searching && search is not { CanWrite: true })
        {
            return Plugin.Refuse($"Configuration Manager {info.Metadata.Version} has no settable SearchString");
        }

        args.TryGetValue(CommandArgs.Hover, out var hover);
        if (!ConfigMenuHover.Set(type, hover))
        {
            return Plugin.Refuse($"Configuration Manager {info.Metadata.Version} does not support hovering a setting");
        }

        window.SetValue(info.Instance, args[CommandArgs.Show] == "true", null);
        if (searching)
        {
            search!.SetValue(info.Instance, text, null);
        }

        if (args.TryGetValue(CommandArgs.Click, out var click))
        {
            return ConfigMenuClick(info.Instance, info.Metadata.Version, click);
        }

        return Plugin.Ok();
    }

    /// <summary>
    /// <c>click</c>: a listed on/off setting's own Set with the other value, as Configuration Manager's DrawBoolField calls
    /// it. The framework's pointer can't press an IMGUI control: Unity's player hands IMGUI no queued or rewritten mouse
    /// event while the game is unfocused, and a press swapped into an OnGUI pass lands on the window's backdrop before the
    /// window. The setting must be one the window lists now, with its plugin's section open, and a label several listed
    /// settings share is refused.
    /// </summary>
    static Dictionary<string, object?> ConfigMenuClick(object manager, Version version, string name)
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        if (manager.GetType().GetField("_filteredSetings", Members)?.GetValue(manager) is not IEnumerable plugins)
        {
            return Plugin.Refuse($"Configuration Manager {version} has no setting list to click in");
        }

        bool searching = !string.IsNullOrEmpty(manager.GetType().GetProperty("SearchString", Members)?.GetValue(manager, null) as string);
        static object? Field(object o, string field) => o.GetType().GetField(field, Members)?.GetValue(o) ?? o.GetType().GetProperty(field, Members)?.GetValue(o, null);
        var listed = plugins.Cast<object>()
            .Where(p => searching || Field(p, "Collapsed") is false)
            .SelectMany(p => (Field(p, "Categories") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
            .SelectMany(c => (Field(c, "Settings") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
            .Where(s => (Field(s, "DispName") as string)?.TrimStart('!') == name && Field(s, "HideSettingName") is not true)
            .ToList();
        if (listed.Count == 0)
        {
            return Plugin.Refuse($"{CommandArgs.Click}={name}: the window lists no setting with that label; search for it, or open its plugin's section");
        }

        if (listed.Count > 1)
        {
            return Plugin.Refuse($"{CommandArgs.Click}={name}: the window lists {listed.Count} settings with that label; narrow it with {CommandArgs.Search}");
        }

        var setting = listed[0];
        if (Field(setting, "SettingType") as Type != typeof(bool))
        {
            return Plugin.Refuse($"{CommandArgs.Click}={name}: only an on/off setting's toggle can be clicked; set others with {CommandNames.Config}");
        }

        if (setting.GetType().GetMethod("Get", Type.EmptyTypes) is not { } get || setting.GetType().GetMethod("Set", new[] { typeof(object) }) is not { } set)
        {
            return Plugin.Refuse($"Configuration Manager {version} has no Get and Set on its settings");
        }

        bool before = (bool)get.Invoke(setting, null);
        set.Invoke(setting, new object[] { !before });
        return (bool)get.Invoke(setting, null) == before
            ? Plugin.Refuse($"{CommandArgs.Click}={name}: the setting is read-only and stayed {before}")
            : Plugin.Ok((CommandArgs.Value, !before));
    }

    static (int Frame, bool HideChat) lastShot = (-1, false);

    /// <summary>
    /// <c>screenshot name=</c>: answers accepted, and at the end of this frame captures the game's own frame, never the
    /// desktop, with ScreenCapture.CaptureScreenshotAsTexture, which holds the HUD overlay focused, unfocused and minimized.
    /// A sample from that frame goes beside it with the camera's pose (<see cref="ScreenshotCamera.Write"/>).
    /// </summary>
    public static Dictionary<string, object?> Screenshot(Dictionary<string, string> args, MonoBehaviour host, string runDir, Trace trace, Action<JsonTextWriter> sample)
    {
        if (!args.TryGetValue(CommandArgs.Name, out var name) || !Regex.IsMatch(name, "^[A-Za-z0-9_-]+$"))
        {
            return Plugin.Refuse($"name={name} names a file: letters, digits, _ and - only");
        }

        if (args.TryGetValue(CommandArgs.HideChat, out var hideChat) && hideChat is not ("true" or "false"))
        {
            return Plugin.Refuse($"{CommandArgs.HideChat} takes true or false");
        }

        if (lastShot.Frame == Time.frameCount && lastShot.HideChat != (hideChat == "true"))
        {
            return Plugin.Refuse("another screenshot has a different hide_chat setting for this frame; retry next frame");
        }

        lastShot = (Time.frameCount, hideChat == "true");
        string file = Protocol.ShotsFolder + "/" + name + ".png";
        host.StartCoroutine(Capture(Path.Combine(runDir, Protocol.ShotsFolder), name, file, trace, sample, lastShot.HideChat));
        return Plugin.Ok((ReplyFields.Accepted, true), (ReplyFields.File, file));
    }

    static IEnumerator Capture(string folder, string name, string file, Trace trace, Action<JsonTextWriter> sample, bool hideChat)
    {
        var messages = hideChat ? SceneSingleton<MessageUI>.i : null;
        var mask = messages != null ? messages.gameObject.AddComponent<CanvasGroup>() : null;
        Texture2D texture;
        string sidecar;
        try
        {
            if (mask != null)
            {
                mask.alpha = 0;
            }
            yield return new WaitForEndOfFrame();
            sidecar = Trace.Render(RecordKinds.Sample, ScreenshotCamera.Attached ? sample : sample + ScreenshotCamera.Write);
            texture = ScreenCapture.CaptureScreenshotAsTexture();
        }
        finally
        {
            if (mask != null)
            {
                mask.alpha = 1;
                UnityEngine.Object.Destroy(mask);
            }
        }

        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
            File.WriteAllText(Path.Combine(folder, name + ".json"), sidecar);
            trace.Event(EventNames.Screenshot, (EventFields.File, file), (EventFields.WPx, texture.width), (EventFields.HPx, texture.height));
        }
        finally
        {
            UnityEngine.Object.Destroy(texture);
        }
    }

    /// <summary>False when the argument is there but isn't a number; a missing one leaves <paramref name="value"/> as it was.</summary>
    internal static bool Number(Dictionary<string, string> args, string key, ref float value) =>
        !args.TryGetValue(key, out var text) || float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>Whether an Encyclopedia definition is of a spawn kind; spawn and catalog both list a kind by it.</summary>
    internal static bool OfKind(UnitDefinition definition, string kind) => kind switch
    {
        CommandArgs.KindMissile => definition is MissileDefinition,
        CommandArgs.KindAircraft => definition is AircraftDefinition,
        CommandArgs.KindVehicle => definition is VehicleDefinition,
        CommandArgs.KindShip => definition is ShipDefinition,
        _ => false,
    };
}

/// <summary>
/// The buttons <c>act</c> holds down, each until a sim time. Applied in LateUpdate, after PlayerControls has read the
/// player's own buttons that frame and, with none held, released the countermeasure trigger; the game's FixedUpdate then
/// deploys while the trigger is on. A fire hold ends once another station is selected or its guided missile loses its last
/// target, which the act would have refused.
/// </summary>
internal sealed class HeldButtons
{
    readonly Aircraft? orderedAircraft;
    List<Unit>? orderedTargets;

    public HeldButtons(Aircraft? aircraft = null) => orderedAircraft = aircraft;
    public bool Active => fireUntil > Time.time || countermeasureUntil > 0;

    float fireUntil, countermeasureUntil, inputUntil;
    WeaponStation? fireStation;
    byte countermeasure;
    (string Action, bool Axis, float Value) input;

    /// <summary>
    /// Holds one of the controller's buttons or axes for <paramref name="seconds"/>; refused while a hold is still down, since a
    /// press written in the frame of the last one's release would reach Rewired as one press with no release between.
    /// </summary>
    public Dictionary<string, object?> Input(string action, bool axis, float value, float seconds)
    {
        if (inputUntil > 0)
        {
            return Plugin.Refuse($"a hold is still held until t={inputUntil:0.##}: wait for it to end (a check on the mod's release) before the next one");
        }

        if (InputController.Press(action, axis, value, true) is { } why)
        {
            return Plugin.Refuse(why);
        }

        Handoff.ReleaseParked();
        input = (action, axis, value);
        inputUntil = Time.time + seconds;
        return Plugin.Ok();
    }

    void LetGoInput()
    {
        if (inputUntil > 0)
        {
            InputController.Press(input.Action, input.Axis, input.Value, false);
            inputUntil = 0;
        }
    }

    public void Fire(WeaponStation station, float seconds)
    {
        fireStation = station;
        if (orderedAircraft != null) orderedTargets = orderedAircraft.weaponManager.GetTargetList().ToList();
        fireUntil = Time.time + seconds;
    }

    public void Countermeasure(byte index, float seconds)
    {
        countermeasure = index;
        countermeasureUntil = Time.time + seconds;
    }

    /// <summary>Lets go of everything, for a restart or a lost aircraft; the game's own controls release the trigger.</summary>
    public void Clear()
    {
        if (orderedAircraft != null && countermeasureUntil > 0 && orderedAircraft.countermeasureTrigger)
            orderedAircraft.Countermeasures(false, countermeasure);
        fireUntil = countermeasureUntil = 0;
        LetGoInput();
    }

    public void Tick()
    {
        var ac = orderedAircraft;
        if (ReferenceEquals(ac, null) && !GameManager.GetLocalAircraft(out ac) || ac == null || ac.disabled)
        {
            Clear();
            return;
        }

        float now = Time.time;
        if (orderedAircraft != null && now < fireUntil)
        {
            if (ac.weaponManager.currentWeaponStation != fireStation) ac.SetActiveStation((byte)ac.weaponStations.IndexOf(fireStation!));
            ac.weaponManager.ClearTargetList();
            foreach (var target in orderedTargets!.AsEnumerable().Reverse())
                if (target != null && !target.disabled) ac.weaponManager.AddTargetList(target);
        }
        if (now >= inputUntil)
        {
            LetGoInput();
        }

        if (now < fireUntil && (ac.weaponManager.currentWeaponStation != fireStation || Act.LaunchesUnguided(fireStation!.WeaponInfo, ac.weaponManager)))
        {
            fireUntil = 0;
        }

        if (now < fireUntil)
        {
            if (orderedAircraft != null && !ac.cockpit.IsDetached()) ac.weaponManager.Fire();
            else ac.pilots[0].Fire();
        }

        if (countermeasureUntil > 0)
        {
            bool pressed = now < countermeasureUntil && ac.radarAlt > 0.2f;
            if (pressed != ac.countermeasureTrigger)
            {
                ac.Countermeasures(pressed, countermeasure);
            }

            if (!pressed)
            {
                countermeasureUntil = 0;
            }
        }
    }
}
