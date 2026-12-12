"""Synthetic Unity objects only. Run with python tests/test_aircraft_triangles.py."""

import sys
import unittest
from pathlib import Path
from types import SimpleNamespace as Obj

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "skills/nuclear-option-modding/scripts"))
from aircraft_triangles import aircraft_definitions, count_triangles


def pointer(kind, value, path_id=1):
    return Obj(type=Obj(name=kind), path_id=path_id, read=lambda: value)


def node(*components, children=(), active=True):
    links = [pointer("Transform", Obj(m_GameObject=pointer("GameObject", c))) for c in children]
    transform = pointer("Transform", Obj(m_Children=links))
    return Obj(m_Name="fixture", m_IsActive=active,
               m_Component=[Obj(component=c) for c in (transform, *components)])


class AircraftTriangles(unittest.TestCase):
    def test_selects_roster_by_script_among_duplicate_names(self):
        def behaviour(script, name="Encyclopedia"):
            ref = Obj(path_id=1, deref=lambda: Obj(peek_name=lambda: script))
            return Obj(type=Obj(name="MonoBehaviour"), peek_name=lambda: name,
                       parse_monobehaviour_head=lambda: Obj(m_Script=ref),
                       read=lambda: Obj(aircraft=[pointer("MonoBehaviour", (name, script))]))

        objects = [behaviour("MapDetails"), behaviour("Encyclopedia", "Other"),
                   behaviour("Encyclopedia")]
        self.assertEqual(aircraft_definitions(objects), [("Encyclopedia", "Encyclopedia")])

    def test_shared_mesh_lod_overlap_ungrouped_cockpit_and_inactive_parent(self):
        mesh = pointer("Mesh", Obj(m_SubMeshes=[Obj(topology=0, indexCount=n) for n in (9, 6)]))
        source = pointer("MeshFilter", Obj(m_Mesh=mesh))
        hull = pointer("MeshRenderer", Obj(m_Enabled=True), 10)
        low = pointer("MeshRenderer", Obj(m_Enabled=True), 11)
        cockpit = pointer("SkinnedMeshRenderer", Obj(m_Enabled=False, m_Mesh=mesh), 12)
        null = pointer("Mesh", None, 0)

        def level(*refs):
            return Obj(renderers=[Obj(renderer=r) for r in refs])

        group = pointer("LODGroup", Obj(m_Enabled=True, m_LODs=[
            level(hull, null), level(hull), level(low)]))
        root = node(group, hull, source, children=[
            node(low, source), node(cockpit), node(active=False, children=[node(cockpit)]),
            node(pointer("SkinnedMeshRenderer", Obj(m_Mesh=null), 13))])
        self.assertEqual(count_triangles(root), (10, 5))
        self.assertEqual(count_triangles(node(hull, source)), (5, 5))

    def test_rejects_non_triangles_and_incomplete_triangles(self):
        for topology, indices in [(1, 6), (0, 5)]:
            mesh = pointer("Mesh", Obj(m_SubMeshes=[Obj(topology=topology, indexCount=indices)]))
            renderer = pointer("SkinnedMeshRenderer", Obj(m_Enabled=True, m_Mesh=mesh))
            with self.subTest(topology=topology), self.assertRaisesRegex(ValueError, "submesh"):
                count_triangles(node(renderer))


if __name__ == "__main__":
    unittest.main()
