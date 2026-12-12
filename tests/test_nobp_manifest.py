import io
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

TESTS = Path(__file__).resolve().parent
ASSETS = TESTS / "NoAgenticFramework.Tests" / "Fixtures" / "asset_names"
sys.path.insert(0, str(TESTS.parent / "skills" / "nuclear-option-modding" / "scripts"))
import export_query
import nobp_manifest


def binding(name, kind="Display", source=""):
    asset = {"type": f"UI.{kind}, UI", "name": name}
    return {"GameAsset": {"asset": asset}, "SourceBundle": source}


class AssetNames(unittest.TestCase):
    def test_only_stock_stem_without_matching_name_of_that_type_fails(self):
        patches = [binding("Panel_0"), binding("Panel"), binding("LABEL_0"),
                   binding("Panel_0", source="other"), binding("Panel_0", kind="Window"),
                   binding(None)]
        self.assertEqual(nobp_manifest.check_names({"Patches": patches}, ASSETS), [
            "Display 'Panel_0': MonoBehaviour/Panel_0.asset has m_Name 'Panel'",
        ])

    def test_no_resolved_scripts_is_an_error(self):
        with patch("export_query.Export.guid_index", return_value={}):
            with self.assertRaisesRegex(ValueError, "no typed"):
                nobp_manifest.check_names({}, ASSETS)

    def test_null_name_uses_locator_but_named_patch_ignores_it(self):
        patches = [binding(None), binding("Panel")]
        for patch in patches:
            patch["GameAsset"]["asset"]["locator"] = "Panel_0"
        self.assertEqual(nobp_manifest.check_names({"Patches": patches}, ASSETS), [
            "Display 'Panel_0': MonoBehaviour/Panel_0.asset has m_Name 'Panel'",
        ])

    def test_name_in_another_file_takes_precedence_over_stem(self):
        doc = {"Patches": [binding("Panel_0")]}
        with change_label("Label_0", "PANEL_0"):
            self.assertEqual(nobp_manifest.check_names(doc, ASSETS), [])

    def test_partial_export_warns_about_unresolved_script(self):
        with change_label("guid: 1", "guid: 9"), patch("sys.stderr", io.StringIO()):
            nobp_manifest.check_names({}, ASSETS)
            self.assertIn("skipped 1", sys.stderr.getvalue())

    def test_multi_object_file_needs_a_resolved_main_id(self):
        export = export_query.Export(ASSETS)
        panel = Path("MonoBehaviour/Panel_0.asset")
        guid, _ = export.metadata[panel]
        for main_id in (None, "99"):
            export.metadata[panel] = (guid, main_id)
            with (self.subTest(main_id=main_id), patch("export_query.Export", return_value=export),
                  patch("sys.stderr", io.StringIO())):
                nobp_manifest.check_names({}, ASSETS)
                self.assertIn("main object", sys.stderr.getvalue())

    def test_duplicate_script_names_are_ambiguous(self):
        export = export_query.Export(ASSETS)
        export.by_guid["3" * 32] = Path("Other/Display.cs")
        with patch("export_query.Export", return_value=export):
            errors = nobp_manifest.check_names({"Patches": [binding("Panel_0")]}, ASSETS)
            self.assertEqual(errors, ["ambiguous script type Display: multiple exported scripts share this name"])

    def test_ambiguous_type_does_not_hide_other_mismatches(self):
        export = export_query.Export(ASSETS)
        export.by_guid["3" * 32] = Path("Other/Window.cs")
        export.by_guid["4" * 32] = Path("UI/Window.cs")
        patches = [binding("Panel_0"), binding("Frame", kind="Window")]
        with patch("export_query.Export", return_value=export):
            errors = nobp_manifest.check_names({"Patches": patches}, ASSETS)
        self.assertEqual(errors, [
            "Display 'Panel_0': MonoBehaviour/Panel_0.asset has m_Name 'Panel'",
            "ambiguous script type Window: multiple exported scripts share this name",
        ])

    def test_unresolved_main_object_can_supply_the_lookup_name(self):
        with change_label("Label_0", "Panel_0\n--- !u!114 &2\nMonoBehaviour:\n  m_Name: Other"), \
                patch("sys.stderr", io.StringIO()):
            errors = nobp_manifest.check_names({"Patches": [binding("Panel_0")]}, ASSETS)
        self.assertEqual(errors, ["Display 'Panel_0': indeterminate, possible match in a skipped asset"])

    def test_unrelated_type_in_skipped_file_does_not_hide_mismatch(self):
        export = export_query.Export(ASSETS)
        export.by_guid["3" * 32] = Path("UI/Window.cs")
        window = ("Label_0\n--- !u!114 &2\nMonoBehaviour:\n"
                  f"  m_Script: {{fileID: 11500000, guid: {'3' * 32}, type: 3}}\n  m_Name: Panel_0")
        with (change_label("Label_0", window), patch("export_query.Export", return_value=export),
              patch("sys.stderr", io.StringIO())):
            errors = nobp_manifest.check_names({"Patches": [binding("Panel_0")]}, ASSETS)
        self.assertEqual(errors, ["Display 'Panel_0': MonoBehaviour/Panel_0.asset has m_Name 'Panel'"])


def change_label(old, new):
    original = export_query.Export.read

    def read(export, path):
        source = original(export, path)
        return source.replace(old, new) if path.stem == "Label_0" else source

    return patch.object(export_query.Export, "read", read)
