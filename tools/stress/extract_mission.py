"""Finds the built-in mission TextAssets in the game's data and writes the named ones as JSON. Usage: extract_mission.py <NuclearOption_Data> <out_dir> [name ...]"""
import os, sys
import UnityPy

data, out = sys.argv[1], sys.argv[2]
wanted = {n.lower() for n in sys.argv[3:]}
os.makedirs(out, exist_ok=True)
for name in sorted(os.listdir(data)):
    if not (name.endswith(".assets") or name.startswith("sharedassets") or name == "resources.assets"):
        continue
    env = UnityPy.load(os.path.join(data, name))
    for obj in env.objects:
        if obj.type.name != "TextAsset":
            continue
        asset = obj.read()
        text = asset.m_Script if isinstance(asset.m_Script, str) else asset.m_Script.decode("utf-8", "replace")
        if '"missionSettings"' not in text[:20000] and '"airbases"' not in text[:200000]:
            continue
        print(f"{name}: {asset.m_Name} ({len(text)} chars)")
        if asset.m_Name.lower() in wanted:
            with open(os.path.join(out, asset.m_Name + ".mission.json"), "w", encoding="utf-8") as f:
                f.write(text)
