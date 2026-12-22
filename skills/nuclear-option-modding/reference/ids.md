# Stock ids, display names and asset names

Lists the stock `jsonKey` behind each display name for aircraft, missiles and ground units. Read it
before you name, keep, delete or reference a stock unit or weapon.

Save files, missions, loadouts, scenarios and Blueprinter ops use `jsonKey`; players and the user
use display names. Look a name up here before grepping the asset export again. Every row is from the
0.34.2 asset export's `MonoBehaviour/<file>.asset`, and the aircraft were rechecked on 0.35.3:
`jsonKey` and `unitName` for units, `weaponName` from `<key>_info.asset` for weapons. The asset file
name is not the key: take keys from this table or the live `Encyclopedia`, never from file names
([game.md](game.md#reading-the-game)).

## Stock asset names

For a unit, `jsonKey` identifies the record and `unitName` is its display name
(`UnitDefinition.cs:13`, `Encyclopedia.cs:252`). A Blueprinter stock patch instead uses the Unity
object's name, serialized as the main object's top-level `m_Name`. AssetRipper can add `_0` to the
file name without changing `m_Name`. If `Panel_0.asset` holds `m_Name: Panel`, use `Panel`. Keep
the suffix when `m_Name` has it.

Blueprinter 2.1.2 looks up `Patches[].GameAsset.asset` by type and case-insensitive name. It uses
the locator only for a null name and skips stock lookup for a nonempty `SourceBundle`
(`PatchManifest.cs:21-45`, `PatchRunner.cs:105-118`, `ResourcesAssetResolver.cs:26-67`).

From the skill folder, check the built manifest against the matching AssetRipper export.

```text
python scripts/nobp_manifest.py check-names <mod.nobp> <ExportedProject/Assets>
```

The check scans `MonoBehaviour/*.asset`. It exits 1 and prints the path and `m_Name` when a stock
name matches a file stem but no object name of that script type. It also exits 1 for ambiguous
script names or a possible match in a skipped asset, without claiming a mismatch. It checks the
remaining patches and warns about skipped files, including multi-object files without a resolved
main object. It refuses an export with no typed, named assets. Exit 0 only rules out this mismatch
in the files checked. A name that matches neither a file stem nor an object name passes unreported.

## Aircraft

| jsonKey | Display name | Asset file |
| --- | --- | --- |
| `Fighter1` | FS-12 Revoker | `FS-12.asset` |
| `Multirole1` | KR-67 Ifrit | `Multirole1.asset` |
| `CAS1` | A-19 Brawler | `CAS1.asset` |
| `SmallFighter1` | FS-20 Vortex | `SmallFighter1.asset` |
| `trainer` | T/A-30 Compass | `Trainer.asset` |
| `VTOLTrainer1` | VT-7 Vagrant | `VTOLTrainer1.asset` |
| `COIN` | CI-22 Cricket | `CI-22.asset` |
| `FastBomber1` | Alkyon AB-4 | `FastBomber1.asset` |
| `Darkreach` | SFB-81 Darkreach | `SFB.asset` |
| `EW1` | EW-25 Medusa | `EW1.asset` |
| `QuadVTOL1` | VL-49 Tarantula | `QuadVTOL1.asset` |
| `AttackHelo1` | SAH-46 Chicane | `AttackHelo1.asset` |
| `UtilityHelo1` | UH-90 Ibis | `UtilityHelo1.asset` |
| `CargoJet1` | C-75 Mercator (new in 0.35) | `CargoJet1.asset` |
| `UCAV1` | Q-4D Hammerhead, a drone (new in 0.35) | `UCAV1.asset` |

Only the Compass and the Ifrit have an arrestor hook, and it is a mount, not a part:
`TailHook_Trainer` and `TailHook_Multirole1` are the only mounts with `tailHook: 1`. The Hyperion's
two deck spawns offer the Cricket, Compass, Ifrit and Medusa (`FleetCarrier1.prefab:22777,23069`).
It launches aircraft by ski jump; it has no catapult. The Revoker is the usual fighter donor
([aircraft.md](aircraft.md#starting-from-a-donor-prefab)).

## Air-to-air missiles

| Weapon key | Display name | Guidance |
| --- | --- | --- |
| `AAM1` | MMR-S3 | medium-range infrared |
| `AAM2` | AAM-29 Scythe | inertial, then terminal radar |
| `AAM3` | IRM-S2 | short-range infrared |
| `AAM4` | AAM-36 Scimitar | long-range ramjet, BVR |

## Air-to-ground weapons

| Key | Display name | Role |
| --- | --- | --- |
| `AGM_heavy` | AGM-68 | large optically guided missile against structures and heavily armoured vehicles: an anti-tank weapon, not the bunker buster |
| `bomb_penetrator1` | GPO-2P Auger | penetrator bomb |

Mounts are named `<key>_<carriage>`: `AAM2_single`, `AAM2_double`, `AAM2_triple`,
`AAM2_double_internal`, `AAM3_quad_internal` and so on, each its own `WeaponMount` asset with its
own `jsonKey`.

## Ground and naval units

| jsonKey | Display name |
| --- | --- |
| `SPAAG1` | AeroSentry SPAAG |
| `SPAAG2` | FGA-57 Anvil (also coded `SPAAG`) |
| `FleetCarrier1` | Hyperion Class Carrier |

The Anvil is a ground gun vehicle, not an aircraft. Both SPAAGs report `code: SPAAG`, so tell them
apart by `jsonKey`.
