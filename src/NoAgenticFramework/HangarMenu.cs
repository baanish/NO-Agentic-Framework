using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using NuclearOption.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using A = NoAgenticFramework.Shared.CommandArgs;
using H = NoAgenticFramework.Shared.HangarRules;

namespace NoAgenticFramework;

/// <summary>
/// <c>hangar</c> (<see cref="HangarRules"/>): the game's aircraft selection menu, driven down the path a player's clicks
/// take. What the menu disables for a player is refused, and a call that throws in the game, as a mod aircraft's preview can,
/// is logged as Unity logs a button's and refused with the exception. The menu's private members are read by name, so a game
/// update that renames one disables <c>hangar</c> alone, and <c>ready</c> names it.
/// </summary>
static class HangarMenu
{
    static readonly (Type Type, string Name)[] Members =
    {
        (typeof(AircraftSelectionMenu), "airbase"), (typeof(AircraftSelectionMenu), "aircraftSelection"), (typeof(AircraftSelectionMenu), "previewAircraft"),
        (typeof(AircraftSelectionMenu), "flyButton"), (typeof(AircraftSelectionMenu), "aircraftName"), (typeof(AircraftSelectionMenu), "info"),
        (typeof(AircraftSelectionMenu), "aircraftInventoryMenu"), (typeof(AircraftSelectionMenu), "loadoutSelector"), (typeof(AircraftSelectionMenu), "loadoutUnaffordable"),
        (typeof(AircraftSelectionMenu), "insufficientWarheads"), (typeof(AircraftSelectionMenu), "fuelLevel"),
        (typeof(LoadoutSelector), "liveryDropdown"), (typeof(LoadoutSelector), "weaponSelectors"),
        (typeof(WeaponSelector), "dropdown"), (typeof(WeaponSelector), "dropdownOptions"),
        (typeof(LeaderboardMenu), "currentMode"),
    };

    static readonly Dictionary<(Type, string), FieldInfo> Fields = new();

    /// <summary>The game member hangar needs that this build lacks, or empty.</summary>
    public static string Missing { get; private set; } = "";

    /// <summary>The open menu, kept from its Initialize; Unity's null once the game destroys it.</summary>
    static AircraftSelectionMenu? menu;
    public static bool IsOpen => menu != null;

    public static void Patch(Harmony harmony)
    {
        Missing = Members.Select(m => Fly.MissingField(m.Type, m.Name)).FirstOrDefault(m => m != null) ?? "";
        var initialize = AccessTools.DeclaredMethod(typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.Initialize));
        if (Missing.Length == 0 && initialize == null)
        {
            Missing = "AircraftSelectionMenu.Initialize";
        }

        if (Missing.Length > 0)
        {
            Plugin.Log.LogWarning($"hangar is disabled: {Missing} is missing in this game build.");
            return;
        }

        foreach (var m in Members)
        {
            Fields[m] = AccessTools.DeclaredField(m.Type, m.Name);
        }

        Missing = Plugin.PatchSite(harmony, CommandNames.Hangar, () => harmony.Patch(initialize, prefix: new HarmonyMethod(typeof(HangarMenu), nameof(InitializePrefix))), initialize);
    }

    // A prefix, so a menu whose Initialize throws while it spawns the preview is still the one the sample reads.
    static void InitializePrefix(AircraftSelectionMenu __instance) => menu = __instance;

    static T? Get<T>(object owner, string name) where T : class => Fields[(owner.GetType(), name)].GetValue(owner) as T;

    public static Dictionary<string, object?> Command(Dictionary<string, string> args)
    {
        if (H.ArgsError(args) is { } wrong)
        {
            return Plugin.Refuse(wrong);
        }

        if (Missing.Length > 0)
        {
            return Plugin.Refuse($"hangar is disabled: {Missing} is missing in this game build");
        }

        if (!GameManager.GetLocalPlayer<Player>(out var player))
        {
            return Plugin.Refuse("no local player yet: wait for ready");
        }

        string action = H.Action(args), value = args[action];
        try
        {
            if (action == A.Open)
            {
                return Open(player, value);
            }

            if (menu == null)
            {
                return Plugin.Refuse($"the aircraft menu is not open: hangar {A.Open}=<airbase> opens it");
            }

            return action switch
            {
                A.Select => Select(menu, value),
                A.Buy => Buy(menu, player),
                A.Livery => Livery(menu, value),
                A.Weapon => Weapon(menu, value, int.Parse(args[A.Station], CultureInfo.InvariantCulture)),
                A.Fuel => Fuel(menu, float.Parse(value, CultureInfo.InvariantCulture)),
                A.FlyNow => FlyNow(menu, player),
                _ => Close(menu),
            };
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return Plugin.Refuse($"the game threw in the aircraft menu on {action}={value}: {e.GetType().Name}: {e.Message}");
        }
    }

    static Dictionary<string, object?> Open(Player player, string name)
    {
        if (InAircraft())
        {
            return Plugin.Refuse("the player is in an aircraft: the aircraft menu opens for a player on the map, in a run with \"observe\": true or once a sortie has ended");
        }

        if (player.AircraftSpawnPending)
        {
            return Plugin.Refuse("the player's aircraft is spawning: wait for own.alive");
        }

        if (menu != null)
        {
            return Plugin.Refuse($"the aircraft menu is already open at {AirbaseName(Get<Airbase>(menu, "airbase"))}: hangar {A.Close}=true first");
        }

        var bases = FactionRegistry.airbaseLookup.Values.Where(a => a != null && a.SavedAirbase != null).ToList();
        var at = bases.FirstOrDefault(a => a.SavedAirbase.UniqueName == name || a.SavedAirbase.DisplayName == name);
        if (at == null)
        {
            return Plugin.Refuse($"{A.Open}={name} is not an airbase of this mission (airbases: {string.Join(", ", bases.Select(a => a.SavedAirbase.UniqueName))})");
        }

        var hq = at.CurrentHQ;
        if (hq == null)
        {
            return Plugin.Refuse($"{name} belongs to no faction, so no player flies from it");
        }

        // The map's own click on an airbase opens nothing after a defeat or at a base with no working hangar (AirbaseMapIcon.ClickIcon).
        if (GameManager.gameResolution == GameResolution.Defeat)
        {
            return Plugin.Refuse("the mission is lost, and the game opens no aircraft menu after a defeat");
        }

        if (!at.AnyHangarsAvailable())
        {
            return Plugin.Refuse($"{name} has no working hangar, so the game opens no aircraft menu there");
        }

        if (!StartScreenShown())
        {
            var early = Plugin.Refuse("the game has not opened its faction screen or map yet, which it does 1 s of sim time after the player joins (never while time is frozen), and a menu opened before it leaves the full map over the cockpit: ask again");
            early[ReplyFields.Pending] = true;
            return early;
        }

        if (player.HQ == null)
        {
            if (hq.preventJoin)
            {
                return Plugin.Refuse($"{name} is {hq.faction.factionName}'s, a faction this mission lets no player join");
            }

            // The faction screen's own Join, which also closes it; its Close resets the time scale, which stays the run's.
            float scale = TimeScaleManager.Scale;
            if (ScreenshotCamera.JoinMenu() is { } join)
            {
                join.JoinFactionCallback(hq);
            }
            else
            {
                player.SetFaction(hq);
                SceneSingleton<DynamicMap>.i.SetFaction(hq);
            }

            TimeScaleManager.Scale = scale;
        }

        if (player.HQ != hq)
        {
            return Plugin.Refuse($"{name} is {hq.faction.factionName}'s, and the player {(player.HQ == null ? "could not join it" : "is with " + player.HQ.faction.factionName)}");
        }

        var ui = SceneSingleton<GameplayUI>.i;
        ui.SelectAirbase(at);
        ui.SelectAircraft();
        return menu == null ? Plugin.Refuse($"the game opened no aircraft menu at {name}") : State(menu, player);
    }

    /// <summary>
    /// Whether the game has given a player with no aircraft its first screen: a second of sim time after the player starts,
    /// Player.WaitShowJoinMenu opens the faction screen, or the map for a player who already has a faction. The map takes its
    /// small cockpit size only when it closes after having been open (DynamicMap.Minimize), which also moves it under
    /// hudMapAnchor, so an aircraft taken from the menu before then has the full-size map over its cockpit.
    /// </summary>
    static bool StartScreenShown()
    {
        var map = SceneSingleton<DynamicMap>.i;
        return ScreenshotCamera.JoinMenu() != null || DynamicMap.mapMaximized || (map != null && map.transform.parent == map.hudMapAnchor);
    }

    static Dictionary<string, object?> Select(AircraftSelectionMenu open, string key)
    {
        var offered = Offered(open);
        var definition = offered.FirstOrDefault(d => d.jsonKey == key);
        if (definition == null)
        {
            bool known = Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key, out var found) && found is AircraftDefinition;
            bool unlisted = (Get<List<AircraftDefinition>>(open, "aircraftSelection") ?? new List<AircraftDefinition>()).Any(d => d != null && d.jsonKey == key);
            return Plugin.Refuse($"{A.Select}={key} is {(unlisted ? "not in the menu's aircraft list, which leaves out event content this mission does not allow" : known ? "an aircraft this airbase does not offer" : "not an aircraft")} (offered here: {string.Join(", ", offered.Select(d => d.jsonKey))})");
        }

        Get<AircraftInventoryMenu>(open, "aircraftInventoryMenu")!.SetSelectedType(definition);
        return Reply(open);
    }

    static Dictionary<string, object?> Buy(AircraftSelectionMenu open, Player player)
    {
        var selected = open.GetSelectedType();
        if (selected == null)
        {
            return Plugin.Refuse("no aircraft is selected, so there is nothing to buy");
        }

        if (player.OwnsAirframe(selected, includeReserved: true))
        {
            return Plugin.Refuse($"the player already owns a {selected.jsonKey}");
        }

        // The menu enables its Buy button only for funds above the price (AircraftInventoryMenu), so exactly the price is refused too.
        if (player.Allocation <= selected.value)
        {
            return Plugin.Refuse($"a {selected.jsonKey} costs {selected.value.ToString(CultureInfo.InvariantCulture)} and the player has {player.Allocation.ToString(CultureInfo.InvariantCulture)}: the menu's Buy button is disabled unless the funds are above the price");
        }

        // The Buy button buys the inventory list's own selection, which a select step set; an aircraft the menu opened on is set here.
        var inventory = Get<AircraftInventoryMenu>(open, "aircraftInventoryMenu")!;
        inventory.SetSelectedType(selected);
        inventory.BuyAirframe();
        return Reply(open);
    }

    static Dictionary<string, object?> Livery(AircraftSelectionMenu open, string name)
    {
        var dropdown = Get<TMP_Dropdown>(Get<LoadoutSelector>(open, "loadoutSelector")!, "liveryDropdown")!;
        int index = dropdown.options.FindIndex(o => o.text == name);
        if (index < 0)
        {
            return Plugin.Refuse($"{A.Livery}={name} is not a livery the menu offers for this aircraft (offered: {string.Join(", ", dropdown.options.Select(o => o.text))})");
        }

        if (LiveryLoading(open))
        {
            return Plugin.Refuse($"the preview is still loading its livery, and the game drops a livery change made meanwhile: wait for {H.LiveryLoadingPath} to be false");
        }

        dropdown.value = index;
        return Reply(open);
    }

    static bool LiveryLoading(AircraftSelectionMenu open) =>
        Get<Aircraft>(open, "previewAircraft") is { } preview && preview != null && preview.TryGetLiveryBehaviour(out var livery) && livery.IsLoading;

    static Dictionary<string, object?> Weapon(AircraftSelectionMenu open, string key, int station)
    {
        var selectors = Get<List<WeaponSelector>>(Get<LoadoutSelector>(open, "loadoutSelector")!, "weaponSelectors") ?? new List<WeaponSelector>();
        if (station >= selectors.Count)
        {
            return Plugin.Refuse(selectors.Count == 0 ? $"{A.Station}={station}: the selected aircraft has no hardpoint sets"
                : $"{A.Station}={station}: the selected aircraft has {selectors.Count} hardpoint sets, 0 to {selectors.Count - 1}");
        }

        var options = Options(selectors[station]);
        int index = options.FindIndex(o => o == (key == H.NoWeapon ? "" : key));
        if (index < 0)
        {
            return Plugin.Refuse($"{A.Weapon}={key} is not a mount station {station} offers here (offered: {string.Join(", ", options.Select(o => o.Length > 0 ? o : H.NoWeapon))})");
        }

        // The menu greys out a set that another set's weapon blocks (HardpointSet.BlockedByOtherHardpoint) and empties it again.
        var dropdown = Get<TMP_Dropdown>(selectors[station], "dropdown")!;
        if (!dropdown.interactable)
        {
            return Plugin.Refuse($"station {station} is greyed out in the menu: a weapon on another hardpoint set blocks it, so empty that set first");
        }

        dropdown.value = index;
        string now = selectors[station].GetValue() is { } mount ? mount.jsonKey : H.NoWeapon;
        return now == key ? Reply(open) : Plugin.Refuse($"the menu set station {station} back to {now} after {A.Weapon}={key}");
    }

    /// <summary>A weapon dropdown's options in its order, each a mount's jsonKey, empty for its Empty entry and for the mixed-values entry a multi-select shows.</summary>
    static List<string> Options(WeaponSelector selector) =>
        ((IEnumerable)Fields[(typeof(WeaponSelector), "dropdownOptions")].GetValue(selector)).Cast<ITuple>().Select(o => o[1] is WeaponMount mount ? mount.jsonKey : "").ToList();

    static Dictionary<string, object?> Fuel(AircraftSelectionMenu open, float level)
    {
        Get<Slider>(open, "fuelLevel")!.value = level;
        return Reply(open);
    }

    static Dictionary<string, object?> FlyNow(AircraftSelectionMenu open, Player player)
    {
        var selected = open.GetSelectedType();
        string blocked = Blocked(open, player);
        if (selected == null || blocked != H.BlockedNone || !Get<Button>(open, "flyButton")!.interactable)
        {
            return Plugin.Refuse($"the Fly button is disabled: {(selected == null ? "no aircraft is selected" : blocked != H.BlockedNone ? $"{H.Blocked} is {blocked}" : "the menu has not enabled it yet, so wait for " + H.Group + "." + H.CanFly)}");
        }

        // The button's own check, which only raises a panel: said here instead.
        var at = Get<Airbase>(open, "airbase");
        if (at != null && !at.CanSpawnAircraft(selected))
        {
            return Plugin.Refuse($"{AirbaseName(at)} has no free hangar that takes a {selected.jsonKey}");
        }

        open.FlyAircraft();
        return Plugin.Ok((H.Selected, selected.jsonKey));
    }

    static Dictionary<string, object?> Close(AircraftSelectionMenu open)
    {
        open.ReturnToMap();
        return Plugin.Ok();
    }

    static Dictionary<string, object?> Reply(AircraftSelectionMenu open) =>
        GameManager.GetLocalPlayer<Player>(out var player) ? State(open, player) : Plugin.Ok();

    /// <summary>What the menu shows now, as the sample's hangar group has it.</summary>
    static Dictionary<string, object?> State(AircraftSelectionMenu open, Player player)
    {
        var reply = Plugin.Ok();
        foreach (var (field, value) in Read(open, player))
        {
            reply[field] = value;
        }

        return reply;
    }

    /// <summary>The airbase's aircraft the menu lists: AircraftInventoryMenu.Initialize leaves out the event content this mission does not allow.</summary>
    static List<AircraftDefinition> Offered(AircraftSelectionMenu open) =>
        (Get<List<AircraftDefinition>>(open, "aircraftSelection") ?? new List<AircraftDefinition>())
        .Where(d => d != null && !d.NotAllowed(MissionManager.AllowEventContent)).ToList();

    /// <summary>A crashed or returned aircraft stays the local aircraft, disabled, for a while; the map's menu opens meanwhile (GameplayUI).</summary>
    static bool InAircraft() => GameManager.GetLocalAircraft(out var ac) && !ac.disabled;

    static string AirbaseName(Airbase? at) => at != null && at.SavedAirbase != null ? at.SavedAirbase.UniqueName : "";

    /// <summary>Why Fly is disabled, in the order AircraftSelectionMenu.Update and UpdateReadouts decide it.</summary>
    static string Blocked(AircraftSelectionMenu open, Player player)
    {
        var selected = open.GetSelectedType();
        return Get<Aircraft>(open, "previewAircraft") == null || selected == null ? H.BlockedNoPreview
            : !player.OwnsAirframe(selected, includeReserved: true) ? H.BlockedNotOwned
            : Get<Image>(open, "loadoutUnaffordable")!.enabled ? H.BlockedLoadoutCost
            : Get<Image>(open, "insufficientWarheads")!.enabled ? H.BlockedWarheads
            : H.BlockedNone;
    }

    static IEnumerable<(string Field, object? Value)> Read(AircraftSelectionMenu open, Player player)
    {
        var selected = open.GetSelectedType();
        var loadout = Get<LoadoutSelector>(open, "loadoutSelector")!;
        var livery = Get<TMP_Dropdown>(loadout, "liveryDropdown")!;
        var selectors = Get<List<WeaponSelector>>(loadout, "weaponSelectors") ?? new List<WeaponSelector>();
        yield return (H.IsOpen, true);
        yield return (H.Airbase, AirbaseName(Get<Airbase>(open, "airbase")));
        yield return (H.Selected, selected != null ? selected.jsonKey : "");
        yield return (H.Shown, Get<TMP_Text>(open, "aircraftName")!.text ?? "");
        yield return (H.Description, Get<TMP_Text>(open, "info")!.text ?? "");
        yield return (H.Owned, selected != null && player.OwnsAirframe(selected, includeReserved: true));
        // The button is the prefab's until the menu's first Update decides it, so the menu's own reasons count too.
        string blocked = Blocked(open, player);
        yield return (H.CanFly, blocked == H.BlockedNone && Get<Button>(open, "flyButton")!.interactable);
        yield return (H.Preview, Get<Aircraft>(open, "previewAircraft") != null);
        yield return (H.Blocked, blocked);
        yield return (H.Aircraft, Offered(open).Select(d => d.jsonKey).ToList());
        yield return (H.Livery, livery.options.Count > 0 && livery.value < livery.options.Count ? livery.options[livery.value].text : "");
        yield return (H.LiveryLoading, LiveryLoading(open));
        yield return (H.Liveries, livery.options.Select(o => o.text).ToList());
        yield return (H.Weapons, selectors.Select(s => s != null && s.GetValue() is { } mount ? mount.jsonKey : H.NoWeapon).ToList());
        yield return (H.FuelFrac, Math.Round(Get<Slider>(open, "fuelLevel")!.value, 3));
        yield return (H.Allocation, Math.Round(player.Allocation, 3));
        yield return (H.Cost, selected != null ? Math.Round(selected.value, 3) : 0);
    }

    /// <summary>
    /// The sample's hangar group, written while the player has no aircraft or the menu is open: <c>open</c> alone while it
    /// is closed. A menu that throws while it is read, as a half-built one can, reads as open with nothing else.
    /// </summary>
    public static void WriteSample(JsonTextWriter w)
    {
        if (Missing.Length > 0 || !GameManager.GetLocalPlayer<Player>(out var player) || (menu == null && InAircraft()))
        {
            return;
        }

        List<(string Field, object? Value)> fields;
        try
        {
            fields = menu != null ? Read(menu, player).ToList() : new List<(string, object?)> { (H.IsOpen, false) };
        }
        catch (Exception)
        {
            fields = new List<(string, object?)> { (H.IsOpen, true) };
        }

        w.WritePropertyName(H.Group);
        w.WriteStartObject();
        foreach (var (field, value) in fields)
        {
            w.WritePropertyName(field);
            if (value is List<string> list)
            {
                w.WriteStartArray();
                foreach (string item in list)
                {
                    w.WriteValue(item);
                }

                w.WriteEndArray();
            }
            else
            {
                w.WriteValue(value);
            }
        }

        w.WriteEndObject();
    }
}
