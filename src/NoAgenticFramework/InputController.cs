using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NoAgenticFramework.Shared;
using Rewired;
using Rewired.Data;

namespace NoAgenticFramework;

/// <summary>
/// Decision 7's input path: a Rewired CustomController on the player whose buttons map to game actions, one per direction of
/// each of <see cref="ActRules.HeldActions"/>, so <c>act hold</c> is a real held input. The game and any mod read it through
/// GetAxisRaw and GetCurrentInputSources as they read a physical button bound to the action (its source's controller type
/// Custom, its element a Button). InputLock switches off only Keyboard, Mouse and Joystick maps, so this is the one Rewired
/// input left on, and Unity's Input never sees it, so it writes no human_input. Its definition goes into Rewired's user data
/// when the first hold makes the controller: Rewired reads a custom controller's definition only then
/// (UserData.GetCustomControllerById, a lookup in the list), so its boot needs no patch. This game's Rewired ignores every
/// controller while the window lacks focus (ignoreInputWhenAppNotInFocus), which a minimized run always does, so a hold
/// lifts that for its length.
/// </summary>
internal static class InputController
{
    /// <summary>An id and type GUID no definition in the game's user data has.</summary>
    const int DefinitionId = 727_001;
    const string TypeGuid = "4e6f4167-656e-7469-6349-6e7075740001";

    static readonly (System.Type Type, string Field)[] Needed =
    {
        (typeof(UserData), "customControllers"), (typeof(CustomController_Editor), "_id"), (typeof(CustomController_Editor), "_name"),
        (typeof(CustomController_Editor), "_key"), (typeof(CustomController_Editor), "_typeGuidString"), (typeof(ControllerElementIdentifier), "_id"),
        (typeof(ControllerElementIdentifier), "_name"), (typeof(ControllerElementIdentifier), "_elementType"),
    };

    static CustomController? controller;
    static bool ignoredUnfocused;

    /// <summary>The first private Rewired member the controller needs that this build lacks, or empty. A missing one disables only <c>act hold</c>.</summary>
    public static readonly string Missing = Needed.Where(n => AccessTools.DeclaredField(n.Type, n.Field) == null).Select(n => n.Type.Name + "." + n.Field).FirstOrDefault() ?? "";

    /// <summary>Presses or lets go of a button (action index times two, plus one for the negative direction); why not, or null.</summary>
    public static string? Press(int button, bool down)
    {
        if (controller == null && (ReInput.isReady ? Create() : "Rewired isn't ready") is { } why)
        {
            return why;
        }

        // InputLock keeps the physical maps off while the focus gate is lifted.
        ReInput.configuration.ignoreInputWhenAppNotInFocus = !down && ignoredUnfocused;
        controller!.SetButtonValue(button, down);
        return null;
    }

    static string? Create()
    {
        var manager = UnityEngine.Object.FindObjectOfType<InputManager_Base>();
        var definitions = (List<CustomController_Editor>)AccessTools.DeclaredField(typeof(UserData), "customControllers").GetValue(manager.userData);
        if (!definitions.Any(d => d.id == DefinitionId))
        {
            definitions.Add(Definition());
        }

        var made = ReInput.controllers.CreateCustomController(DefinitionId);
        if (made == null)
        {
            return "Rewired made no controller from the framework's definition";
        }

        // An empty map in the first map category and custom controller layout, with a button bound to each direction of each action.
        var player = ReInput.players.GetPlayer(0);
        player.controllers.AddController(made, removeFromOtherPlayers: true);
        int category = ReInput.mapping.MapCategories.First().id, layout = ReInput.mapping.CustomControllerLayouts.FirstOrDefault()?.id ?? 0;
        player.controllers.maps.AddEmptyMap(ControllerType.Custom, made.id, category, layout);
        var map = player.controllers.maps.GetMap(ControllerType.Custom, made.id, category, layout);
        for (int i = 0; i < ActRules.HeldActions.Length * 2; i++)
        {
            map.CreateElementMap(ReInput.mapping.GetActionId(ActRules.HeldActions[i / 2]), i % 2 == 0 ? Pole.Positive : Pole.Negative, i, ControllerElementType.Button,
                AxisRange.Full, false);
        }

        map.enabled = true;
        controller = made;
        ignoredUnfocused = ReInput.configuration.ignoreInputWhenAppNotInFocus;
        Plugin.Log.LogInfo($"Input controller added to player 0 with {string.Join(", ", map.AllMaps.Select(m => m.elementIdentifierName + " to " + ReInput.mapping.GetAction(m.actionId).name))}");
        return null;
    }

    static CustomController_Editor Definition()
    {
        var definition = new CustomController_Editor();
        Set(definition, "_id", DefinitionId);
        Set(definition, "_name", Protocol.PluginName + " input");
        Set(definition, "_key", Protocol.PluginGuid);
        Set(definition, "_typeGuidString", TypeGuid);
        for (int i = 0; i < ActRules.HeldActions.Length * 2; i++)
        {
            string name = ActRules.HeldActions[i / 2] + " " + (i % 2 == 0 ? CommandArgs.Plus : CommandArgs.Minus);
            var element = new ControllerElementIdentifier();
            Set(element, "_id", i);
            Set(element, "_name", name);
            Set(element, "_elementType", ControllerElementType.Button);
            definition.elementIdentifiers.Add(element);
            definition.buttons.Add(new CustomController_Editor.Button(name, i));
        }

        return definition;
    }

    static void Set(object target, string field, object value) => AccessTools.DeclaredField(target.GetType(), field).SetValue(target, value);
}
