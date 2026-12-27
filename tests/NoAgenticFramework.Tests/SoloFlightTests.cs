using static NoAgenticFramework.Shared.SoloFlightRules;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class SoloFlightTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("only the sole host can start or keep a flight", SoleHost),
        ("a resting stick and throttle noise do not take the aircraft back", ControlMovement),
        ("the flight menu distinguishes a parked autopilot from manual control", WhoFlies),
    };

    static void SoleHost()
    {
        Expect(Alone(true, 1, 1), "the local host alone");
        Expect(!Alone(false, 1, 1), "a client");
        Expect(!Alone(true, 2, 1), "another player is connecting");
        Expect(!Alone(true, 2, 2), "another player has joined");
        Expect(!Alone(true, 1, 2), "another player is still in the mission");
    }

    static void ControlMovement()
    {
        Expect(!Moved(0.06f, -0.06f, 0.02f, -0.04f, 0.04f), "at the dead zones");
        Expect(Moved(-0.07f, 0, 0, 0, 0), "pitch");
        Expect(Moved(0, 0.07f, 0, 0, 0), "roll");
        Expect(Moved(0, 0, -0.07f, 0, 0), "rudder");
        Expect(Moved(0, 0, 0, 0.05f, 0), "throttle moved from its starting position");
        Expect(Moved(0, 0, 0, 0, -0.05f), "custom axis");
    }

    static void WhoFlies()
    {
        ExpectText(Pilot(null, false), "You have control");
        ExpectText(Pilot("taxi", false), "Autopilot: taxiing to the runway");
        ExpectText(Pilot("takeoff", false), "Autopilot: taking off");
        ExpectText(Pilot("land", false), "Autopilot: landing");
        ExpectText(Pilot(null, true), "Autopilot: holding the brakes");
    }
}
