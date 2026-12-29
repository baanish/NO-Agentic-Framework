using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The pure rule of camera: each mode's arguments, and the numbers an orbit and a pose take.</summary>
internal static class CameraRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("camera's arguments: orbit, attached, free and cockpit take all of theirs, game none; numbers finite, distance above 0, pitch inside 90 either way, a cockpit look inside the game's head limits; lint names the target", Args),
        ("a camera target type@faction picks a unit by its type and faction, which lint takes without a mission name", TypeAtFaction),
        ("blend_s and fov_deg on an orbit, an attached or a free camera, look_at in place of a free camera's angles; lint names the look_at unit", BlendLookAtFov),
        ("a camera blend carries the incoming speed through a reversal and lands at rest", BlendMotion),
    };

    static void BlendMotion()
    {
        static float Position(float elapsed, float speed)
        {
            var (ease, carry) = CameraRules.Blend(elapsed, 4);
            return 20 - 40 * ease + speed * carry;
        }

        Expect(Position(2, 16) == 8, "halfway through a reversal, carry 8 degrees of the incoming sweep");
        Expect(Math.Abs((Position(0.001f, 348) - 20) / 0.001f - 348) < 0.2, "start with the chase camera's speed");
        Expect(Math.Abs(Position(3.999f, 348) + 20) < 0.0002, "ease to a stop");
        Expect(Position(1, 0) == 13.75f, "a stationary start keeps the original smoothstep");
        Expect(CameraRules.Blend(0, 4) == (0, 0) && CameraRules.Blend(4, 4) == (1, 0) && CameraRules.Blend(0, 0) == (1, 0), "frozen, landed, cut");
        Expect(CameraRules.BlendRadius(0.04f, 0.08f, 0.5f, 0) == 0.06f, "a close blend stays between its endpoints");
        Expect(CameraRules.BlendRadius(5, 2, 0.5f, -4) == 0.1f, "inward motion stops short of the subject");
    }

    static string? Error(params (string Key, string Value)[] args) => CameraRules.ArgsError(args.ToDictionary(a => a.Key, a => a.Value));

    static readonly (string, string)[] Orbit = { ("mode", "orbit"), ("target", "Wing1"), ("distance_m", "40"), ("hdg_deg", "-30"), ("pitch_deg", "-10") };

    static void Args()
    {
        Expect(Error(Orbit) is null && Error(("mode", "free"), ("x", "1"), ("z", "-2"), ("alt_msl_m", "3500"), ("hdg_deg", "400"), ("pitch_deg", "89.9")) is null
            && Error(("mode", "game")) is null, "a whole orbit, a whole free pose, game alone");
        ExpectText(Error(("mode", "pan"))!, "mode=pan is not a camera mode: use mode=orbit|attached|free|game|cockpit|map");
        (string, string)[] attached = [("mode", "attached"), .. Orbit[1..]];
        Expect(Error(attached) is null, "a whole attached camera");
        Expect(Error([.. attached, ("aim_y_m", "1.5")]) is null, "an attached shot can move just its aim height");
        ExpectText(Error([.. attached, ("aim_x_m", "NaN")])!, "aim_x_m=NaN is not a number");
        ExpectText(Error([.. attached, ("aim_y_m", "1e40")])!, "aim_y_m=1e40 is outside the camera's numeric range");
        ExpectContains(Error([.. Orbit, ("aim_z_m", "5")])!, "mode=orbit takes");
        ExpectText(Error(attached[..4])!, "mode=attached takes target, distance_m, hdg_deg, pitch_deg, and optionally blend_s, fov_deg, aim_x_m, aim_y_m, aim_z_m");
        ExpectText(Error([.. attached[..2], ("distance_m", "-5"), .. attached[3..]])!, "distance_m=-5: the camera's distance from the unit in metres, above 0");
        ExpectText(Error([.. attached[..4], ("pitch_deg", "-90")])!, "pitch_deg=-90: the camera's degrees above the unit's wing plane, inside -90 to 90");
        ExpectText(Error(Orbit[..4])!, "mode=orbit takes target, distance_m, hdg_deg, pitch_deg, and optionally blend_s, fov_deg");
        ExpectText(Error(("mode", "game"), ("target", "own"))!, "mode=game takes no other argument");
        ExpectText(Error([.. Orbit[..3], ("hdg_deg", "east"), Orbit[4]])!, "hdg_deg=east is not a number");
        ExpectText(Error([.. Orbit[..3], ("hdg_deg", "Infinity"), Orbit[4]])!, "hdg_deg=Infinity is not a number");
        ExpectText(Error([.. Orbit[..2], ("distance_m", "0"), .. Orbit[3..]])!, "distance_m=0: the camera's distance from the unit in metres, above 0");
        ExpectText(Error([.. Orbit[..4], ("pitch_deg", "90")])!, "pitch_deg=90: the camera's degrees above the unit, inside -90 to 90");
        ExpectText(Error(("mode", "free"), ("x", "1"), ("z", "2"), ("alt_msl_m", "3"), ("hdg_deg", "0"), ("pitch_deg", "-95"))!, "pitch_deg=-95: degrees up, negative looking down, inside -90 to 90");
        Expect(Error(("mode", "cockpit"), ("hdg_deg", "-165"), ("pitch_deg", "65")) is null, "a cockpit look at the game's head limits");
        ExpectText(Error(("mode", "cockpit"), ("hdg_deg", "-65"))!, "mode=cockpit takes hdg_deg, pitch_deg");
        ExpectText(Error(("mode", "cockpit"), ("hdg_deg", "170"), ("pitch_deg", "0"))!, "hdg_deg=170: degrees right of the nose, negative left, inside -165 to 165 as the game turns the pilot's head");
        ExpectText(Error(("mode", "cockpit"), ("hdg_deg", "0"), ("pitch_deg", "-70"))!, "pitch_deg=-70: degrees up from the nose, negative looking down, inside -65 to 65 as the game turns the pilot's head");

        const string Step = "{ \"camera\": { \"mode\": \"orbit\", \"target\": \"TARGET\", \"distance_m\": 40, \"hdg_deg\": 150, \"pitch_deg\": -10 } }, ";
        ScenarioFileTests.Parse(Step.Replace("TARGET", "own") + ScenarioFileTests.Check);
        ScenarioFileTests.Parse("""
            { "camera": { "mode": "attached", "target": "own", "distance_m": 5, "hdg_deg": 90, "pitch_deg": 10,
                          "aim_x_m": -2, "aim_y_m": 1, "aim_z_m": 3, "blend_s": 2, "fov_deg": 20 } },
            """ + ScenarioFileTests.Check);
        ExpectContains(ScenarioFileTests.Errors(Step.Replace("TARGET", "Nobody") + ScenarioFileTests.Check)[0], "steps[0].camera.target: no unit in the mission or an earlier spawn is named \"Nobody\"");
        ExpectText(ScenarioFileTests.Errors("{ \"camera\": { \"mode\": \"game\", \"distance_m\": 40 } }, " + ScenarioFileTests.Check)[0], "steps[0].camera: mode=game takes no other argument");
    }

    static void BlendLookAtFov()
    {
        (string, string)[] free = [("mode", "free"), ("x", "1"), ("z", "2"), ("alt_msl_m", "30")];
        Expect(Error([.. Orbit, ("blend_s", "4"), ("fov_deg", "30")]) is null && Error([("mode", "attached"), .. Orbit[1..], ("blend_s", "0.5")]) is null
            && Error([.. free, ("look_at", "own"), ("fov_deg", "120")]) is null && Error([.. free, ("hdg_deg", "90"), ("pitch_deg", "0"), ("blend_s", "2"), ("fov_deg", "1")]) is null,
            "an orbit and an attached camera blend, a free camera looks at a unit or holds its angles, each with a field of view");
        ExpectText(Error([.. Orbit, ("blend_s", "0")])!, "blend_s=0: the sim seconds the camera takes to move to this pose, above 0");
        ExpectText(Error([.. Orbit, ("blend_s", "soon")])!, "blend_s=soon is not a number");
        ExpectText(Error([.. Orbit, ("fov_deg", "150")])!, "fov_deg=150: the vertical field of view in degrees, 1 to 120 as the game's camera takes it");
        ExpectText(Error([.. Orbit, ("fov_deg", "0.5")])!, "fov_deg=0.5: the vertical field of view in degrees, 1 to 120 as the game's camera takes it");
        ExpectText(Error([.. free, ("look_at", "own"), ("hdg_deg", "90")])!, "mode=free takes x, z, alt_msl_m, look_at, and optionally blend_s, fov_deg");
        ExpectText(Error([.. free, ("hdg_deg", "90")])!, "mode=free takes x, z, alt_msl_m, hdg_deg, pitch_deg, or look_at in place of hdg_deg and pitch_deg, and optionally blend_s, fov_deg");
        ExpectText(Error([.. Orbit, ("look_at", "own")])!, "mode=orbit takes target, distance_m, hdg_deg, pitch_deg, and optionally blend_s, fov_deg");
        ExpectText(Error(("mode", "cockpit"), ("hdg_deg", "0"), ("pitch_deg", "0"), ("fov_deg", "30"))!, "mode=cockpit takes hdg_deg, pitch_deg");

        const string Step = "{ \"camera\": { \"mode\": \"free\", \"x\": 1, \"z\": 2, \"alt_msl_m\": 30, \"look_at\": \"TARGET\", \"blend_s\": 3, \"fov_deg\": 25 } }, ";
        ExpectText(ScenarioFileTests.Parse(Step.Replace("TARGET", "own") + ScenarioFileTests.Check).Steps[0].Label, "mode=free x=1 z=2 alt_msl_m=30 look_at=own blend_s=3 fov_deg=25");
        ScenarioFileTests.Parse(Step.Replace("TARGET", "FleetCarrier1@Primeva") + ScenarioFileTests.Check);
        ExpectContains(ScenarioFileTests.Errors(Step.Replace("TARGET", "Nobody") + ScenarioFileTests.Check)[0], "steps[0].camera.look_at: no unit in the mission or an earlier spawn is named \"Nobody\"");
    }

    static void TypeAtFaction()
    {
        Expect(CameraRules.TypeAtFaction("FleetCarrier1@Primeva") == ("FleetCarrier1", "Primeva"), "type@faction splits at the @");
        foreach (var name in new[] { "own", "SAM1", "@Primeva", "FleetCarrier1@" })
        {
            Expect(CameraRules.TypeAtFaction(name) is null, $"{name} names no type and faction");
        }

        const string Step = "{ \"camera\": { \"mode\": \"attached\", \"target\": \"TARGET\", \"distance_m\": 40, \"hdg_deg\": 150, \"pitch_deg\": -10 } }, ";
        ExpectText(ScenarioFileTests.Parse(Step.Replace("TARGET", "FleetCarrier1@Primeva") + ScenarioFileTests.Check).Steps[0].Label,
            "mode=attached target=FleetCarrier1@Primeva distance_m=40 hdg_deg=150 pitch_deg=-10");
        ExpectContains(ScenarioFileTests.Errors(Step.Replace("TARGET", "FleetCarrier1@") + ScenarioFileTests.Check)[0], "steps[0].camera.target: no unit in the mission or an earlier spawn is named \"FleetCarrier1@\"");
    }
}
