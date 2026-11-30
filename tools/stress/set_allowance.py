"""Sets every faction's playerJoinAllowance in a mission JSON, so joining players can afford more than the cheapest aircraft. Usage: set_allowance.py <mission.json> <amount>"""
import json, sys

path, amount = sys.argv[1], float(sys.argv[2])
m = json.load(open(path, encoding="utf-8"))
for f in m["factions"]:
    f["playerJoinAllowance"] = amount
json.dump(m, open(path, "w", encoding="utf-8"), indent=1)
print([(f["factionName"], f["playerJoinAllowance"]) for f in m["factions"]])
