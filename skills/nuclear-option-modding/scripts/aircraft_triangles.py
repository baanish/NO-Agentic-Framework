"""Inventory authored aircraft triangles in local NuclearOption_Data without launching Unity."""

import argparse
from pathlib import Path


def present(pointer):
    return pointer is not None and pointer.path_id != 0


def aircraft_definitions(objects):
    for obj in objects:
        if obj.type.name != "MonoBehaviour" or obj.peek_name() != "Encyclopedia":
            continue
        script = obj.parse_monobehaviour_head().m_Script
        if present(script) and script.deref().peek_name() == "Encyclopedia":
            return [ref.read() for ref in obj.read().aircraft if present(ref)]
    raise ValueError("Encyclopedia aircraft roster not found")


def later_only(group):
    if not group.m_Enabled or not group.m_LODs:
        raise ValueError("Expected an enabled LODGroup with at least one level")
    levels = [
        {entry.renderer.path_id for entry in level.renderers if present(entry.renderer)}
        for level in group.m_LODs
    ]
    return set().union(*levels[1:]) - levels[0]


def count_triangles(root):
    whole = enabled = 0
    excluded = set()
    pending = [root]
    while pending:
        obj = pending.pop()
        if not obj.m_IsActive:
            continue
        components = {}
        for entry in obj.m_Component:
            ref = entry.component
            if not present(ref):
                continue
            kind = ref.type.name
            if kind not in ("Transform", "LODGroup", "MeshFilter", "MeshRenderer", "SkinnedMeshRenderer"):
                continue
            if kind in components:
                raise ValueError(f"Duplicate {kind} on {obj.m_Name}")
            components[kind] = ref

        if "LODGroup" in components:
            if obj is not root:
                raise ValueError("Unexpected nested LODGroup")
            excluded = later_only(components["LODGroup"].read())

        for child in components["Transform"].read().m_Children:
            if present(child):
                target = child.read().m_GameObject
                if present(target):
                    pending.append(target.read())

        for kind in ("MeshRenderer", "SkinnedMeshRenderer"):
            ref = components.get(kind)
            if ref is None or ref.path_id in excluded:
                continue
            renderer = ref.read()
            source = components["MeshFilter"].read() if kind == "MeshRenderer" else renderer
            if not present(source.m_Mesh):
                continue
            for part in source.m_Mesh.read().m_SubMeshes:
                if part.topology != 0 or part.indexCount % 3:
                    raise ValueError(f"Invalid triangle submesh on {obj.m_Name}")
                triangles = part.indexCount // 3
                whole += triangles
                if renderer.m_Enabled:
                    enabled += triangles
    return whole, enabled


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("data", type=Path, help="Path to NuclearOption_Data")
    data = parser.parse_args().data

    import UnityPy
    from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator

    env = UnityPy.load(str(data / "resources.assets"))
    env.typetree_generator = TypeTreeGenerator(env.file.unity_version)
    env.typetree_generator.load_local_dll_folder(str(data / "Managed"))

    print("| Aircraft | Whole | Enabled only |")
    print("| --- | ---: | ---: |")
    for aircraft in aircraft_definitions(env.objects):
        if not present(aircraft.unitPrefab):
            continue
        name = f"{aircraft.jsonKey} (event)" if aircraft.isEventContent else aircraft.unitName
        whole, enabled = count_triangles(aircraft.unitPrefab.read())
        print(f"| {name} | {whole:,} | {enabled:,} |")


if __name__ == "__main__":
    main()
