"""Writes a mission of N airborne KR-67 (Multirole1) slots for Primeva: the clients' slots in rows of 4 abreast, SPACING
metres apart, at the group template's airborne start (3,000 m MSL, heading 0, 220 m/s), and the host's lead slot HOST_BACK
metres behind them. Peers join one by one about 6 s apart and each flies on from its slot as it spawns, so they string out
into a column along the track; the host spawns first, so a slot far enough back puts it at the column's tail.
Usage: make_formation.py <group_airborne.mission.json> <out.mission.json> [n=16] [spacing_m=80] [host_back_m=0]"""
import copy, json, sys

src, out = sys.argv[1], sys.argv[2]
n = int(sys.argv[3]) if len(sys.argv) > 3 else 16
spacing = float(sys.argv[4]) if len(sys.argv) > 4 else 80.0
host_back = float(sys.argv[5]) if len(sys.argv) > 5 else 0.0
m = json.load(open(src, encoding="utf-8"))
lead = m["aircraft"][0]
m["aircraft"] = []
for i in range(n):
    slot = copy.deepcopy(lead)
    slot["UniqueName"] = "Agentic_Own" if i == 0 else f"Agentic_Peer{i + 1}"
    slot["globalPosition"]["x"] = lead["globalPosition"]["x"] + spacing * (i % 4 - 1.5)
    slot["globalPosition"]["z"] = lead["globalPosition"]["z"] - spacing * (i // 4) - (host_back if i == 0 else 0.0)
    slot["playerControlledPriority"] = -i
    m["aircraft"].append(slot)
m["missionSettings"]["description"] = f"{n} KR-67 slots for Primeva heading north at 3,000 m, the host's {host_back:.0f} m behind the rest."
json.dump(m, open(out, "w", encoding="utf-8"), indent=1)
print(n, "slots")
