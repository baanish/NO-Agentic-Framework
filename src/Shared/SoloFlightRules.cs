using System;

namespace NoAgenticFramework.Shared;

internal static class SoloFlightRules
{
    public static bool Alone(bool host, int connections, int players) => host && connections == 1 && players == 1;

    public static bool Moved(float pitch, float roll, float yaw, float throttleChange, float customChange) =>
        Math.Abs(pitch) > 0.06f || Math.Abs(roll) > 0.06f || Math.Abs(yaw) > 0.06f
        || Math.Abs(throttleChange) > 0.04f || Math.Abs(customChange) > 0.04f;

    public static string Pilot(string? mode, bool parked) => mode switch
    {
        CommandArgs.ModeTaxi => "Autopilot: taxiing to the runway",
        CommandArgs.ModeTakeoff => "Autopilot: taking off",
        CommandArgs.ModeLand => "Autopilot: landing",
        _ => parked ? "Autopilot: holding the brakes" : "You have control",
    };
}
