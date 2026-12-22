"""Sets the player's aircraft in templates/airborne.mission.json and writes the missions derived from it: the same player
start plus AI opponents (hostile_fighter, ground_threats), the player parked on a runway (runway_start), the player where
the game spawns one at an airbase (hangar_start), and no player aircraft at all (menu_start).
Each opponent starts just outside the range at which its own combat AI first fires at the player's KR-67, so it fires from its
own firing solution without dead air. For a radar opponent that is where its radar finds the KR-67's small return, well short
of its weapon's reach. Each distance's measurement and each ground height's source is beside it.
  python tools/make_missions.py                                  the templates in templates/
  python tools/make_missions.py --out <dir> --bandit-m 38900     a tuning copy of hostile_fighter in <dir>
"""
import argparse
import copy
import json
import math
import pathlib

root = pathlib.Path(__file__).resolve().parents[1]
base = json.loads((root / "templates" / "airborne.mission.json").read_text(encoding="utf-8"))
PLAYER_X, PLAYER_Z = 27341.97, -25992.4355  # the airborne start, flying north (+z)
SOUTH = {"x": 0.0, "y": 1.0, "z": 0.0, "w": 0.0}  # yaw 180: facing the player
NM = 1852.0

# The player's aircraft in every template, with the game's default loadout (an empty savedLoadout takes
# aircraftParameters.loadouts[1]): stations 0 27mm Autocannon x540, 1 AAM-29 Scythe (AAM2) x6, 2 IRM-S2 (AAM3) x2; IR flares
# and a Radar ECM, no chaff. Its AircraftDefinition (resources.assets): spawnOffset 2.30 m up and 1.40 m back, restRotation's
# pitch -1.0.
PLAYER_TYPE, PLAYER = "Multirole1", "KR-67 Ifrit (Multirole1)"
SPAWN_UP, SPAWN_FORWARD, REST_PITCH = 2.30, -1.40, -1.0
base["aircraft"][0]["type"] = PLAYER_TYPE
base["missionSettings"]["description"] = f"NO Agentic Framework template: a {PLAYER} airborne at 3,000 m MSL, heading 0, 220 m/s, with both factions present."

# Bandit1 at 17.0 km (9.2 nm). A radar sees a target out to maxRange * radarSize^0.25 / minSignal (RadarParams, Radar); a
# Fighter1's (maxRange 40 km, minSignal 0.5, a 30 deg cone, a scan every 4 s; resources.assets) sees the KR-67 (radarSize
# 0.0015) only at 15.7 km, inside its AAM-29's reach, so it fires as soon as its radar finds it. Unpinned, its first look
# finds nothing and it turns for its nearest airbase, the player leaving its radar's cone about 10 s in, so it must have the
# player in reach before then: from 17.0 km the KR-67 at throttle 0.8 is inside 15.7 km about 4 s in, and the radar's next
# scan finds it by 8 s in.
BANDIT_M = 17000.0
BANDIT_LAUNCH = ("its radar finds a KR-67 at about 15.7 km and its first AAM2 leaves then, measured at 8.3 nm (15.3 km) with the player in a KR-67 "
                 "flying straight at it, which from here comes 4 to 8 s after mission start")

# SAM1 10.3 km ahead, 350 m west of the player's track on flat ground: the collider surface of terrain2_tile189
# (sharedassets1.assets, Terrain1) is 46.6 m there, plus 1 m. A RadarSAM1's radar (maxRange 25 km, minSignal 0.5, all round, a
# scan every 4 s; resources.assets) sees the KR-67 at 9.8 km slant (the rule at Bandit1). Its turret picks a target at the
# scan after the one that found it and fires once it has held it 0.7 s (TargetDetector, Turret), so it launches 4.7 to 8.7 s
# after the KR-67 comes inside 9.8 km, 5.4 s in at throttle 0.8, and its warning comes before AAA1's first hit, 20 s in.
SAM1 = (26992.0, 47.6, -15650.0)
SAM_LAUNCH = ("its radar finds a KR-67 at 9.8 km slant and it launches 4.7 to 8.7 s later, measured at 8.1 km with the player in a KR-67, "
              "which from here comes 10 to 14 s after mission start")

# AAA1 on the player's track, its slant range from the start (3,000 m MSL) its gun's first engagement plus 1 nm. A SPAAG1
# first hits a jet passing over it at 3,000 m at about 2.95 km slant range, once past it and going away; it launches no
# missile. 2,954 m + 1,852 m = 4,806 m slant over 2,918 m of height is 3,819 m ahead. The ground there is 82.6 m, plus 2 m.
AAA_SLANT_M = 2954.0 + NM
AAA1 = (27342.0, 84.6, round(PLAYER_Z + (AAA_SLANT_M ** 2 - (3000.0 - 82.6) ** 2) ** 0.5, 1))
AAA_HIT = ("its gun's first hit was measured at 2.95 km slant range on a Fighter1 and 3.08 km on a KR-67, each flying over it at 3,000 m "
           "and past it, the KR-67's 20 s after mission start")

parser = argparse.ArgumentParser()
parser.add_argument("--out", default=str(root / "templates"))
parser.add_argument("--bandit-m", type=float, default=BANDIT_M)
args = parser.parse_args()
out = pathlib.Path(args.out)


def unit(kind_fields, type_, faction, name, x, y, z, rotation):
    u = {"type": type_, "faction": faction, "UniqueName": name, "globalPosition": {"x": x, "y": y, "z": z}, "rotation": rotation,
         "CaptureStrength": {"IsOverride": False, "Value": 0.0}, "CaptureDefense": {"IsOverride": False, "Value": 0.0}}
    u.update(kind_fields)
    return u


def save(mission, path):
    path.write_text(json.dumps(mission, indent=2) + "\n", encoding="utf-8")


def write(name, description, aircraft=(), vehicles=()):
    mission = copy.deepcopy(base)
    mission["missionSettings"]["description"] = description
    mission["aircraft"] += list(aircraft)
    mission["vehicles"] += list(vehicles)
    save(mission, out / f"{name}.mission.json")


fighter = {"playerControlled": False, "playerControlledPriority": 0, "savedLoadout": {"Selected": []}, "livery": 0, "liveryType": "Builtin",
           "liveryName": "", "fuel": 1.0, "skill": 1.0, "bravery": 0.5, "startingSpeed": 220.0}
write("hostile_fighter",
      f"NO Agentic Framework template: the airborne start (a {PLAYER} for Primeva at 3,000 m MSL, heading 0, 220 m/s) and Bandit1, a Boscali "
      f"Fighter1 {args.bandit_m / 1000:.1f} km ({args.bandit_m / NM:.1f} nm) ahead at 3,000 m flying toward it, whose AI starts in combat: just outside "
      f"the range its radar finds the KR-67, so its own AI finds it and fires; {BANDIT_LAUNCH}.",
      aircraft=[unit(fighter, "Fighter1", "Boscali", "Bandit1", PLAYER_X, 3000.0, round(PLAYER_Z + args.bandit_m, 1), SOUTH)])

if out == root / "templates":
    save(base, out / "airborne.mission.json")

    # The player parked on Sandrift Airbase's runway (Primeva, the player's side), facing north on the line the landing AI
    # rolls out along, x 27876 to 27877. The origin starts spawnOffset.y plus 0.12 m above the runway's collider surface there
    # (mesh airbase1 in sharedassets1.assets), and the jet settles onto its gear.
    surface_y = 136.93
    runway = copy.deepcopy(base)
    player = runway["aircraft"][0]
    player["globalPosition"] = {"x": 27877.0, "y": round(surface_y + SPAWN_UP + 0.12, 2), "z": -19300.0}
    player["startingSpeed"] = 0.0
    runway["missionSettings"]["description"] = (
        f"NO Agentic Framework template: the player's {PLAYER} for Primeva parked on Sandrift Airbase's runway (Primeva), at its south end facing north "
        "along it (x 27877, z -19300), at rest, for fly mode=takeoff; no opponent.")
    save(runway, out / "runway_start.mission.json")

    # The player's aircraft where the game spawns one at Sandrift Airbase: shelter1 (1), priority 10, the first hangar
    # Airbase.TrySpawnAircraft tries. Hangar.SpawnAircraft puts the aircraft at the hangar's spawnTransform
    # (sharedassets1.assets, Terrain1/NetworkBuildings) moved by the type's spawnOffset (up, forward) and turned by its
    # restRotation. Its doors stay shut until fly mode=taxi runs the hangar's own door sequence.
    shelter_x, shelter_y, shelter_z, shelter_yaw = 27568.49, 135.35, -19405.85, 69.0
    yaw, pitch = math.radians(shelter_yaw), math.radians(REST_PITCH)
    hangar = copy.deepcopy(base)
    player = hangar["aircraft"][0]
    player["globalPosition"] = {"x": round(shelter_x + math.sin(yaw) * SPAWN_FORWARD, 2), "y": round(shelter_y + SPAWN_UP, 2),
                                "z": round(shelter_z + math.cos(yaw) * SPAWN_FORWARD, 2)}
    # The yaw turn, then restRotation's pitch about the turned x axis: a quaternion product written out.
    player["rotation"] = {"x": round(math.cos(yaw / 2) * math.sin(pitch / 2), 6), "y": round(math.sin(yaw / 2) * math.cos(pitch / 2), 6),
                          "z": round(-math.sin(yaw / 2) * math.sin(pitch / 2), 6), "w": round(math.cos(yaw / 2) * math.cos(pitch / 2), 6)}
    player["startingSpeed"] = 0.0
    hangar["missionSettings"]["description"] = (
        f"NO Agentic Framework template: the player's {PLAYER} for Primeva where the game spawns one at Sandrift Airbase (Primeva): in shelter1 (1), "
        f"its hangar of the highest priority that spawns a {PLAYER_TYPE}, facing {shelter_yaw:03.0f}, at rest, doors shut, for fly mode=taxi; no opponent.")
    save(hangar, out / "hangar_start.mission.json")

    # No player aircraft: the player starts on the game's faction screen, as in the game's own missions, for an observer whose
    # steps take an aircraft through the aircraft menu (hangar open=Sandrift Airbase, examples/hangar).
    menu = copy.deepcopy(hangar)
    menu["aircraft"] = []
    menu["missionSettings"]["description"] = (
        "NO Agentic Framework template: no player aircraft, so the player starts on the faction screen; Sandrift Airbase is Primeva's, "
        "for an observer's hangar steps; no opponent.")
    save(menu, out / "menu_start.mission.json")

    # The sortie with a strike (examples/flight/sortie): hangar_start's jet with one mount per hardpoint set, each from that
    # set's own weaponOptions on the Multirole1 prefab's WeaponManager (resources.assets). No external GPO-500 mount holds
    # more than 2. A list of any length but the 7 sets loads the default loadout instead
    # (WeaponManager.InitializeWeaponManager). Cricket1, a Boscali CI-22 Cricket (COIN) with all 6 of its sets empty, so
    # unarmed, flies north up the sortie's southbound leg at 1,500 m, placed to be about 10 km ahead of the jet as it rolls
    # out, inside the 11.2 km at which the jet's radar first tracks it.
    strike = copy.deepcopy(hangar)
    strike["aircraft"][0]["savedLoadout"] = {"Selected": [{"Key": k} for k in (
        "autocannon_27mm_internal", "AAM2_triple_internal", "AAM2_triple_internal", "AAM3_single_internal", "bomb_500_double", "bomb_500_double",
        "TailHook_Multirole1")]}
    leg_x, leg_z, leg_hdg, cricket_m = 28621.0, -18903.0, 184.3, 19300.0
    leg = math.radians(leg_hdg)
    cricket = {**fighter, "savedLoadout": {"Selected": [{"Key": ""}] * 6}, "startingSpeed": 150.0}
    north = {"x": 0.0, "y": round(math.sin(leg / 2 - math.pi / 2), 6), "z": 0.0, "w": round(math.cos(leg / 2 - math.pi / 2), 6)}
    strike["aircraft"].append(unit(cricket, "COIN", "Boscali", "Cricket1", round(leg_x + math.sin(leg) * cricket_m, 1), 1500.0,
                                   round(leg_z + math.cos(leg) * cricket_m, 1), north))
    strike["missionSettings"]["description"] = (
        f"NO Agentic Framework template: hangar_start (the player's {PLAYER} for Primeva in Sandrift Airbase's shelter1 (1), at rest, doors shut) "
        "with a strike loadout: the 27mm gun, AAM-29 x6 in the forward and rear bays, IRM-S2 x2 in the side bays and GPO-500 x8 on double racks on "
        f"the four wing pylons. Cricket1, an unarmed Boscali CI-22 Cricket, starts {cricket_m / 1000:.1f} km south at 1,500 m flying north up the line of "
        f"examples/flight/sortie's southbound leg (heading {leg_hdg:.1f} through x {leg_x:.0f}, z {leg_z:.0f}); an ai path to x "
        f"{leg_x - math.sin(leg) * 9000.0:.0f}, z {leg_z - math.cos(leg) * 9000.0:.0f} holds it there.")
    save(strike, out / "hangar_strike.mission.json")

    # A private loopback group (decision 11): the airborne start and three more airborne playerControlled slots for Primeva,
    # 1 km apart to the east. The host joins first and takes the slot of the highest playerControlledPriority, the airborne
    # start; each client takes the next as it joins (Spawner.TrySpawnPlayerControlled), and its aircraft sets its faction
    # (Aircraft.OnStartServer). An unused slot is never spawned.
    group = copy.deepcopy(base)
    for i in range(1, 4):
        peer = copy.deepcopy(group["aircraft"][0])
        peer["UniqueName"] = f"Agentic_Peer{i + 1}"
        peer["globalPosition"]["x"] = PLAYER_X + 1000.0 * i
        peer["playerControlledPriority"] = -i
        group["aircraft"].append(peer)
    group["missionSettings"]["description"] = (
        f"NO Agentic Framework template: four airborne slots for a loopback group, each a {PLAYER} for Primeva at 3,000 m MSL, heading 0, 220 m/s, "
        "1 km apart to the east of the airborne start: the host takes the first, Agentic_Own, and each client the next as it joins; no opponent.")
    save(group, out / "group_airborne.mission.json")

    # A loopback group's furball (examples/group/furball): its slots on opposing sides. A slot spawns only as its peer joins,
    # some seconds into the host's mission, so the first client's Boscali Fighter1 starts 17 km ahead of the host's start and
    # 1 km east, flying at it: about 10 km from the host when the scenario hands both to the combat AI. The third slot, a
    # Primeva bystander 10 km west flying north, stays out of the fight.
    furball_m = 17000.0
    slot = {**fighter, "playerControlled": True, "playerControlledPriority": -1}
    bystander = copy.deepcopy(base["aircraft"][0])
    bystander.update(UniqueName="Agentic_Peer3", playerControlledPriority=-2)
    bystander["globalPosition"]["x"] = PLAYER_X - 10000.0
    write("group_furball",
          f"NO Agentic Framework template: three airborne slots on opposing sides for a loopback group's furball. The host takes Agentic_Own, a {PLAYER} "
          f"for Primeva at the airborne start (3,000 m MSL, heading 0, 220 m/s); the first client Agentic_Peer2, a Boscali Fighter1 {furball_m / 1000:.0f} km "
          "ahead and 1 km east at 3,000 m flying at it, about 10 km from it once both have joined; the second client Agentic_Peer3, a "
          f"{PLAYER} for Primeva 10 km west of the start heading north, out of the fight; no AI unit.",
          aircraft=[unit(slot, "Fighter1", "Boscali", "Agentic_Peer2", PLAYER_X + 1000.0, 3000.0, PLAYER_Z + furball_m, SOUTH), bystander])

    ground = {"holdPosition": True, "skill": 0.7, "waypoints": []}
    write("ground_threats",
          f"NO Agentic Framework template: the airborne start (a {PLAYER} for Primeva at 3,000 m MSL, heading 0, 220 m/s) and two Boscali ground threats "
          f"holding position ahead of it: SAM1, a RadarSAM1 radar SAM site {(SAM1[2] - PLAYER_Z) / 1000:.1f} km ({(SAM1[2] - PLAYER_Z) / NM:.1f} nm) ahead, "
          f"just outside the range its radar finds the KR-67 ({SAM_LAUNCH}), and AAA1, a SPAAG1 anti-aircraft gun {(AAA1[2] - PLAYER_Z) / 1000:.1f} km ahead "
          f"on the player's track, {AAA_SLANT_M / 1000:.1f} km slant range from the start: just outside its gun's reach plus 1 nm ({AAA_HIT}).",
          vehicles=[unit(ground, "RadarSAM1", "Boscali", "SAM1", *SAM1, SOUTH),
                    unit(ground, "SPAAG1", "Boscali", "AAA1", *AAA1, SOUTH)])
