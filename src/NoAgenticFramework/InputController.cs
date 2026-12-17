using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NoAgenticFramework.Shared;
using Rewired;
using Rewired.Data;

namespace NoAgenticFramework;

/// <summary>
/// Decision 7's input path: a Rewired CustomController on the player whose buttons map to game actions, one per direction of
/// each action in Rewired's list, and whose axes map to <see cref="ActRules.AxisActions"/>, so <c>act hold</c> is a real held
/// input. The game and any mod read it through GetAxisRaw and GetCurrentInputSources as they read a physical button or stick
/// bound to the action (its source's controller type Custom, its element a Button or an Axis). InputLock switches off only Keyboard and Joystick maps and the Mouse controller, so this is the one Rewired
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
    const string ZoomView = "Zoom View";

    static readonly (System.Type Type, string Field)[] Needed =
    {
        (typeof(UserData), "customControllers"), (typeof(CustomController_Editor), "_id"), (typeof(CustomController_Editor), "_name"),
        (typeof(CustomController_Editor), "_key"), (typeof(CustomController_Editor), "_typeGuidString"), (typeof(ControllerElementIdentifier), "_id"),
        (typeof(ControllerElementIdentifier), "_name"), (typeof(ControllerElementIdentifier), "_elementType"),
    };

    static CustomController? controller;
    static string[] actions = new string[0];
    static bool ignoredUnfocused;
    static Action? firstWrite;
    static int madeFrame;
    static int scrollFramesLeft;

    /// <summary>The first private Rewired member the controller needs that this build lacks, or empty. A missing one disables only <c>act hold</c>.</summary>
    public static readonly string Missing = Needed.Where(n => AccessTools.DeclaredField(n.Type, n.Field) == null).Select(n => n.Type.Name + "." + n.Field).FirstOrDefault() ?? "";

    /// <summary>
    /// Presses or lets go of the action's button in the direction of <paramref name="value"/>'s sign, or with
    /// <paramref name="axis"/> holds its axis at <paramref name="value"/> or back at 0; why not, or null.
    /// </summary>
    public static string? Press(string action, bool axis, float value, bool down)
    {
        bool made = controller == null;
        if (made && (ReInput.isReady ? Create() : "Rewired isn't ready") is { } why)
        {
            return why;
        }

        int index = Array.IndexOf(actions, action);
        if (index < 0)
        {
            return $"hold={action} is not an action of this game build's Rewired (valid: {string.Join(", ", actions)})";
        }

        // InputLock keeps the physical maps off while the focus gate is lifted.
        ReInput.configuration.ignoreInputWhenAppNotInFocus = !down && ignoredUnfocused;
        Action write = axis
            ? () => controller!.SetAxisValue(Array.IndexOf(ActRules.AxisActions, action), down ? value : 0)
            : () => controller!.SetButtonValue(index * 2 + (value > 0 ? 0 : 1), down);

        // Rewired never reports a press written in the frame its controller was made (GetButtonDown stays false), so the
        // first press waits for the next frame.
        firstWrite = null;
        if (made)
        {
            madeFrame = UnityEngine.Time.frameCount;
            firstWrite = write;
            return null;
        }

        write();
        return null;
    }

    /// <summary>
    /// <paramref name="notches"/> on Zoom View, the action the game binds the mouse wheel to (DynamicMap.MapControls zooms the
    /// full map by it), since InputLock keeps the physical mouse off; why not, or null. <paramref name="zoomView"/> says whether
    /// they went to Zoom View: only while a Mouse map that binds it is on (<see cref="InputRules.WheelZoomsView"/>), so the
    /// game's chat box or a mod that switches the player's Mouse maps off stops them, as it stops a person's wheel. The axis
    /// holds at most one notch, so the notches spread over one frame each, as a person rolls them.
    /// </summary>
    public static string? Scroll(float notches, out bool zoomView)
    {
        zoomView = false;
        if (scrollFramesLeft > 0 || ReInput.isReady && ReInput.players.GetPlayer(0).GetAxis(ZoomView) != 0)
        {
            return "Zoom View is still rolling the last scroll; wait for it, as a check with a within does";
        }

        if (ReInput.isReady)
        {
            int action = ReInput.mapping.GetActionId(ZoomView);
            if (!InputRules.WheelZoomsView(ReInput.players.GetPlayer(0).controllers.maps.GetAllMaps(ControllerType.Mouse).Select(m => (m.enabled, m.ContainsAction(action)))))
            {
                return null;
            }
        }

        int frames = Math.Max(1, (int)Math.Ceiling(Math.Abs(notches)));
        if (Press(ZoomView, true, notches / frames, true) is { } why)
        {
            return why;
        }

        scrollFramesLeft = frames;
        zoomView = true;
        return null;
    }

    /// <summary>
    /// Writes the first press once the frame that made the controller has passed, and lets go of a scroll once the game has
    /// read it for its frames: a write shows in the frame it lands or the next, by when in the frame it lands, so the frames
    /// are counted as the player's axis reads them.
    /// </summary>
    public static void Tick()
    {
        if (scrollFramesLeft > 0 && ReInput.players.GetPlayer(0).GetAxis(ZoomView) != 0 && --scrollFramesLeft == 0)
        {
            Press(ZoomView, true, 0, false);
        }

        if (firstWrite == null || UnityEngine.Time.frameCount <= madeFrame) return;
        firstWrite();
        firstWrite = null;
    }

    static string? Create()
    {
        actions = ReInput.mapping.Actions.Select(a => a.name).ToArray();
        var manager = UnityEngine.Object.FindFirstObjectByType<InputManager_Base>();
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

        // An empty map in the first map category and custom controller layout, with a button bound to each direction of each
        // action and an axis to each axis action.
        var player = ReInput.players.GetPlayer(0);
        player.controllers.AddController(made, removeFromOtherPlayers: true);
        int category = ReInput.mapping.MapCategories.First().id, layout = ReInput.mapping.CustomControllerLayouts.FirstOrDefault()?.id ?? 0;
        player.controllers.maps.AddEmptyMap(ControllerType.Custom, made.id, category, layout);
        var map = player.controllers.maps.GetMap(ControllerType.Custom, made.id, category, layout);
        for (int i = 0; i < actions.Length * 2; i++)
        {
            map.CreateElementMap(ReInput.mapping.GetActionId(actions[i / 2]), i % 2 == 0 ? Pole.Positive : Pole.Negative, i, ControllerElementType.Button,
                AxisRange.Full, false);
        }

        for (int i = 0; i < ActRules.AxisActions.Length; i++)
        {
            map.CreateElementMap(ReInput.mapping.GetActionId(ActRules.AxisActions[i]), Pole.Positive, actions.Length * 2 + i, ControllerElementType.Axis,
                AxisRange.Full, false);
        }

        map.enabled = true;
        controller = made;
        ignoredUnfocused = ReInput.configuration.ignoreInputWhenAppNotInFocus;
        Plugin.Log.LogInfo($"Input controller added to player 0 with {map.ButtonMaps.Count} buttons and axes {string.Join(", ", map.AllMaps.Where(m => m.elementType == ControllerElementType.Axis).Select(m => m.elementIdentifierName + " to " + ReInput.mapping.GetAction(m.actionId).name))}; Rewired's actions: {string.Join(", ", actions)}");
        return null;
    }

    static CustomController_Editor Definition()
    {
        var definition = new CustomController_Editor();
        Set(definition, "_id", DefinitionId);
        Set(definition, "_name", Protocol.PluginName + " input");
        Set(definition, "_key", Protocol.PluginGuid);
        Set(definition, "_typeGuidString", TypeGuid);
        for (int i = 0; i < actions.Length * 2; i++)
        {
            string name = actions[i / 2] + " " + (i % 2 == 0 ? CommandArgs.Plus : CommandArgs.Minus);
            definition.elementIdentifiers.Add(Identifier(i, name, ControllerElementType.Button));
            definition.buttons.Add(new CustomController_Editor.Button(name, i));
        }

        for (int i = 0; i < ActRules.AxisActions.Length; i++)
        {
            int id = actions.Length * 2 + i;
            definition.elementIdentifiers.Add(Identifier(id, ActRules.AxisActions[i], ControllerElementType.Axis));
            definition.axes.Add(new CustomController_Editor.Axis(ActRules.AxisActions[i]) { elementIdentifierId = id });
        }

        return definition;
    }

    static ControllerElementIdentifier Identifier(int id, string name, ControllerElementType type)
    {
        var element = new ControllerElementIdentifier();
        Set(element, "_id", id);
        Set(element, "_name", name);
        Set(element, "_elementType", type);
        return element;
    }

    static void Set(object target, string field, object value) => AccessTools.DeclaredField(target.GetType(), field).SetValue(target, value);
}
