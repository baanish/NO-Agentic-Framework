using System;
using System.Collections.Generic;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rules behind the sample's angles and the observation events, Unity-free so the tests pin them. The plugin
/// passes in vector components from the game (global axes: x east, y up, z north).
/// </summary>
public static class ObservationRules
{
    /// <summary>Compass degrees of a horizontal direction, clockwise from north (+z) toward east (+x), in [0, 360) to two decimals.</summary>
    public static double CompassDeg(double x, double z) => Wrap360(Math.Atan2(x, z) * 180 / Math.PI);

    /// <summary>A compass bearing seen from a heading: clockwise from the nose, in [0, 360).</summary>
    public static double RelativeDeg(double bearingDeg, double headingDeg) => Wrap360(bearingDeg - headingDeg);

    /// <summary>Nose above the horizon, from the forward vector's vertical part.</summary>
    public static double PitchDeg(double forwardY) => Math.Asin(Math.Max(-1, Math.Min(1, forwardY))) * 180 / Math.PI;

    /// <summary>Bank, positive with the right wing down, from the right and up vectors' vertical parts.</summary>
    public static double RollDeg(double rightY, double upY) => Math.Atan2(-rightY, upY) * 180 / Math.PI;

    /// <summary>
    /// Body rates in deg/s from an angular velocity in the body's own frame (rad/s, Unity's x right, y up, z forward, each
    /// positive clockwise looking along its axis), signed as the sample's attitude: pitch nose up, roll right wing down, yaw nose right.
    /// </summary>
    public static (double PitchDps, double RollDps, double YawDps) BodyRatesDps(double wx, double wy, double wz) =>
        (-wx * 180 / Math.PI, -wz * 180 / Math.PI, wy * 180 / Math.PI);

    /// <summary>
    /// Angle of attack and sideslip in degrees from the air-relative velocity in the body's frame: the nose above the flight path
    /// is positive attack, the aircraft moving to the right of its nose positive sideslip. Both 0 below 1 m/s.
    /// </summary>
    public static (double AoaDeg, double SideslipDeg) AirAnglesDeg(double vx, double vy, double vz)
    {
        double speed = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        return speed < 1 ? (0, 0) : (Math.Atan2(-vy, vz) * 180 / Math.PI, Math.Asin(vx / speed) * 180 / Math.PI);
    }

    /// <summary>The sea-level air density the game's fly-by-wire measures dynamic pressure against (ControlsFilter.cs:226).</summary>
    public const double SeaLevelDensity = 1.225;

    /// <summary>Equivalent airspeed: the true airspeed at sea-level density that gives the same dynamic pressure.</summary>
    public static double EasMps(double tasMps, double airDensity) => tasMps * Math.Sqrt(Math.Max(0, airDensity) / SeaLevelDensity);

    /// <summary>
    /// What flies the pilot, by the game state's class name, as one of <see cref="SampleFields.PilotStates"/>; the framework's
    /// hold runs inside the player's own state, so <paramref name="holding"/> tells it apart.
    /// </summary>
    public static string PilotWord(string? stateClass, bool holding) => stateClass switch
    {
        "PilotPlayerState" => holding ? "hold" : "player",
        "AIPilotCombatModes" => "combat",
        "AIPilotTakeoffState" or "AIHeloTakeoffState" => "takeoff",
        "AIHeloLandingState" or "AIPilotLandingState" or "AIPilotShortLandingState" => "landing",
        "AIPilotTaxiState" => "taxi",
        "PilotParkedState" => "parked",
        _ => "other",
    };

    /// <summary>
    /// An aircraft against a runway over the ground, from (dx, dz), the aircraft minus the touchdown point, and (fx, fz), the landing
    /// direction, on the global axes (x east, z north): how far right of the centreline it is, and how far short of the touchdown point.
    /// </summary>
    public static (double LateralM, double ToTouchdownM) RunwayOffsetsM(double dx, double dz, double fx, double fz)
    {
        double length = Math.Sqrt(fx * fx + fz * fz);
        return ((dx * fz - dz * fx) / length, -(dx * fx + dz * fz) / length);
    }

    /// <summary>The landing gear's state (LandingGear.GearState by name) as one of <see cref="SampleFields.GearStates"/>.</summary>
    public static string GearWord(string gearState) => gearState switch
    {
        "LockedRetracted" => "up",
        "LockedExtended" => "down",
        "Extending" => "extending",
        "Retracting" => "retracting",
        _ => "unknown",
    };

    /// <summary>
    /// Hit when the missile went off on a unit or by its fuse within <see cref="Protocol.HitRangeM"/> of its target, where the
    /// game detonates relative to it. Shot down, stopped by the ground or removed there is a miss, however close.
    /// </summary>
    public static string MissileResult(double? targetRangeM, string reason) =>
        targetRangeM <= Protocol.HitRangeM && reason is EventFields.Impact or EventFields.Proximity ? EventFields.Hit : EventFields.Miss;

    /// <summary>
    /// Why a missile ended: damage setting it off first (it detonated inside Missile.TakeDamage), then from Missile.Detonate's
    /// arguments the ground or sea, then a unit's armor, then a fuse near the target; anything else is self-destruct. Null
    /// <paramref name="detonated"/> means it was disabled without detonating.
    /// </summary>
    public static string MissileReason((bool HitArmor, bool HitTerrain, bool ShotDown)? detonated, double? targetRangeM) => detonated switch
    {
        null => EventFields.Removed,
        { ShotDown: true } => EventFields.ShotDown,
        { HitTerrain: true } => EventFields.Terrain,
        { HitArmor: true } => EventFields.Impact,
        _ => targetRangeM <= Protocol.HitRangeM ? EventFields.Proximity : EventFields.SelfDestruct,
    };

    /// <summary>
    /// <see cref="TruthFields.ClosingMps"/>: the missile's velocity relative to its target (<paramref name="relV"/>, missile minus
    /// target) along the line from the missile to the target (<paramref name="toTarget"/>), so a missile flying straight at a
    /// target flying away closes at the difference of their speeds. 0 at zero range, where the line has no direction.
    /// </summary>
    public static double ClosingMps((double X, double Y, double Z) toTarget, (double X, double Y, double Z) relV)
    {
        double range = Math.Sqrt(toTarget.X * toTarget.X + toTarget.Y * toTarget.Y + toTarget.Z * toTarget.Z);
        return range > 0 ? (relV.X * toTarget.X + relV.Y * toTarget.Y + relV.Z * toTarget.Z) / range : 0;
    }

    /// <summary>
    /// Whether a missile's HUD marker shows it live or outdated, by the HUD in use. The 2D HUD keeps the flag on its marker
    /// (HUDUnitMarker.outdated), which 0.35 stops updating under the 3D HUD, since CombatHUD.UpdateMarkers runs the check only
    /// while drawUnitMarkers (CombatHUD.cs:958, 279-281). The 3D HUD draws a track spotted in the last 4 s at the missile and an
    /// older one at its last known position (PhysicalHUDMarkerManager.cs:557-576, TrackingInfo.Observed).
    /// </summary>
    public static string MissileMarker(bool hud3d, bool markerOutdated, bool trackObserved) =>
        (hud3d ? !trackObserved : markerOutdated) ? SampleFields.MarkerOutdated : SampleFields.MarkerLive;

    /// <summary>
    /// Whether <c>truth.units</c> lists a named unit: every one but a missile, scenery and the local player's own aircraft, which
    /// is never its own contact. Another player's aircraft (a joined client's on a Steam host, another peer's in a group) spawns
    /// from its playerControlled slot under the slot's UniqueName (Spawner.cs:433-472), and lint takes that name as a unit, so it
    /// is listed.
    /// </summary>
    public static bool TruthListsUnit(bool missileOrScenery, bool localPlayersAircraft) => !missileOrScenery && !localPlayersAircraft;

    /// <summary>One part's share of <c>hp_frac</c>, which averages it over the parts: its hit points as a fraction of new (100), none once detached.</summary>
    public static double PartHealth(float hitPoints, bool detached) => detached ? 0 : Math.Max(0, Math.Min(1, hitPoints / 100.0));

    /// <summary>
    /// How long an RWR ping stays in <c>threats.rwr</c>: the life of the map's ping line, the one vanilla display every ping
    /// gets and the one that follows the emitter's live position (RadarMapVis, DynamicMap.cs:21-48).
    /// </summary>
    public static float RwrLifeS(bool detected, bool isTarget) => isTarget ? 4f : detected ? 2f : 1f;

    /// <summary>
    /// Whether a listed UI instance (its Graphic enabled and active in the hierarchy) can be seen: every canvas above it
    /// enabled, not <paramref name="culled"/> by a RectMask2D it lies wholly outside, an effective alpha above zero, and its
    /// rect, centred at <paramref name="xPx"/>, <paramref name="yPx"/> with that size, at least partly on a screen of
    /// <paramref name="screenW"/> by <paramref name="screenH"/> pixels. A stencil Mask, or a RectMask2D clipping it only in
    /// part, leaves it visible.
    /// </summary>
    public static bool UiVisible(bool canvas, bool culled, double alpha, double xPx, double yPx, double wPx, double hPx, double screenW, double screenH) =>
        canvas && !culled && alpha > 0 && xPx + wPx / 2 > 0 && xPx - wPx / 2 < screenW && yPx + hPx / 2 > 0 && yPx - hPx / 2 < screenH;

    /// <summary>
    /// A screen direction as <c>rot_deg</c> measures it: counter-clockwise from up, in [0, 360) to two decimals, from a
    /// vector with x right and y up. An arrow rotated by this angle points its up axis along the vector.
    /// </summary>
    public static double ScreenDeg(double right, double up) => Wrap360(Math.Atan2(up, right) * 180 / Math.PI - 90);

    /// <summary>
    /// An angle in [0, 360) to two decimals. Rounded before the turn into range, so 359.999 reads 0 rather than 360, and after
    /// it, so 0.01 doesn't read 0.0099999.
    /// </summary>
    public static double Wrap360(double deg) => Math.Round((Math.Round(deg, 2) % 360 + 360) % 360, 2) % 360;

    /// <summary>
    /// The <c>ui</c> command's list: the graphics whose name holds <paramref name="filter"/>, any case (every one for an empty
    /// filter), by path, at most <paramref name="max"/>, and how many more matched.
    /// </summary>
    public static (List<(string Name, string Path, bool Visible)> Listed, int More) UiListing(IEnumerable<(string Name, string Path, bool Visible)> graphics, string filter, int max)
    {
        var matched = graphics.Where(g => g.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(g => g.Path, StringComparer.Ordinal).ToList();
        return (matched.Take(max).ToList(), Math.Max(0, matched.Count - max));
    }

    /// <summary>
    /// Why <c>watch</c> refuses <paramref name="names"/>, or null. A name no Graphic in <paramref name="all"/> carries (a typo, a
    /// container with no Graphic of its own, a clone the mod hasn't made yet) is refused with the closest names that exist,
    /// unless <paramref name="absentOk"/> says the scenario means to watch it absent.
    /// </summary>
    public static string? WatchRefusal(IReadOnlyList<string> names, IReadOnlyList<string> all, bool absentOk) =>
        absentOk || names.Where(n => !all.Contains(n)).ToList() is not { Count: > 0 } unmatched ? null
        : string.Join("; ", unmatched.Select(n => $"no UI graphic is named {n} (closest: {string.Join(", ", ClosestNames(n, all))})"))
            + ". Watch the GameObject that holds the Image or text, once the mod has made it; call ui filter=<part of a name> lists them;"
            + $" {CommandArgs.AbsentOk}=true watches a name that may never appear";

    public static string JoinUiText(IEnumerable<string> parts) =>
        string.Join(" ", parts.Select(p => p.Trim()).Where(p => p.Length > 0));

    /// <summary>
    /// The scene's graphic names closest to a watched <paramref name="name"/> that none carries, for its refusal: those holding
    /// it first, then by edit distance, ignoring case; at most three.
    /// </summary>
    public static List<string> ClosestNames(string name, IEnumerable<string> names) => names.Distinct()
        .OrderBy(n => n.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1)
        .ThenBy(n => EditDistance(n.ToLowerInvariant(), name.ToLowerInvariant())).ThenBy(n => n, StringComparer.Ordinal)
        .Take(3).ToList();

    /// <summary>A frames event's mean, 95th and 99th percentiles (nearest rank) of one or more frame times in ms, to three decimals.</summary>
    public static (double MeanMs, double P95Ms, double P99Ms) FrameStats(IReadOnlyList<float> frameMs)
    {
        var sorted = frameMs.OrderBy(ms => ms).ToList();
        double Percentile(double p) => Math.Round(sorted[(int)Math.Ceiling(p * sorted.Count) - 1], 3);
        return (Math.Round(sorted.Average(), 3), Percentile(0.95), Percentile(0.99));
    }

    /// <summary>
    /// An aircraft's mass, centre of mass and inertia tensor about that centre, all in aircraft axes, from the rigid bodies its
    /// parts ride on. Each body comes as its mass, its centre of mass, Unity's principal moments (Rigidbody.inertiaTensor) and the
    /// three principal axes they act about (Rigidbody.inertiaTensorRotation applied to x, y and z). The game never sets an inertia
    /// tensor, so Unity's own, from each body's colliders, is the one it flies. Each body's tensor moves to the common centre by
    /// the parallel axis theorem, I + m (|d|^2 E - d d^T). With simple physics every part rides the root body, so the sum is that
    /// one body as Unity holds it.
    /// </summary>
    public static (double MassKg, double[] Com, double[,] Inertia) MassProperties(IReadOnlyList<(double MassKg, double[] Com, double[] Principal, double[][] Axes)> bodies)
    {
        double mass = bodies.Sum(b => b.MassKg);
        var com = new double[3];
        for (int i = 0; i < 3; i++)
        {
            com[i] = bodies.Sum(b => b.MassKg * b.Com[i]) / mass;
        }

        var inertia = new double[3, 3];
        foreach (var (bodyKg, bodyCom, principal, axes) in bodies)
        {
            var d = new[] { bodyCom[0] - com[0], bodyCom[1] - com[1], bodyCom[2] - com[2] };
            double d2 = d[0] * d[0] + d[1] * d[1] + d[2] * d[2];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    inertia[i, j] += Enumerable.Range(0, 3).Sum(k => principal[k] * axes[k][i] * axes[k][j]) + bodyKg * ((i == j ? d2 : 0) - d[i] * d[j]);
                }
            }
        }

        return (mass, com, inertia);
    }

    /// <summary>Levenshtein distance: the fewest single-character insertions, deletions and substitutions from a to b.</summary>
    static int EditDistance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }

        return row[b.Length];
    }
}

/// <summary>
/// Which renderers' names UI readback reads again at a sample, so a graphic that takes a watched name at any time, by a
/// rename or by a Graphic added to its GameObject, is seen within <see cref="PeriodS"/> of wall time and one sample. Each
/// sample takes the next slice of the renderer list, sized by the wall time since the sample before, so the whole list is
/// read once a period at any sample rate and the reads spread over the period's samples instead of landing in one.
/// </summary>
public sealed class UiNameSweep
{
    /// <summary>Seconds of wall time in which every renderer's name is read again.</summary>
    public const double PeriodS = 1;

    int cursor;
    double? last;

    /// <summary>The slice of a list of <paramref name="count"/> renderers to read at <paramref name="now"/>, from Start, wrapping; none at the first call.</summary>
    public (int Start, int Count) Next(int count, double now)
    {
        double elapsed = last is { } before ? Math.Max(0, now - before) : 0;
        last = now;
        if (count == 0)
        {
            return (0, 0);
        }

        int start = cursor % count;
        int read = (int)Math.Min(count, Math.Ceiling(count * elapsed / PeriodS));
        cursor = (start + read) % count;
        return (start, read);
    }

    /// <summary>Whether index <paramref name="i"/> of a list of <paramref name="count"/> lies in <paramref name="slice"/>.</summary>
    public static bool Covers((int Start, int Count) slice, int i, int count) => (i - slice.Start + count) % count < slice.Count;
}
