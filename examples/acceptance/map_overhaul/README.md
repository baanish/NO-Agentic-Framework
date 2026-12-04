# NO Map Overhaul acceptance

These scenarios drive NO Map Overhaul's map tools with the `input` step alone, with the game in the background, and check the mod's own UI through `ui` readback.

| Scenario | Covers |
| --- | --- |
| `rail_and_keys` | `H` opens and closes the rail, `4` and `5` pick Pen and Waypoint, `Shift+1` and `Shift+2` pick a Broadcast channel. |
| `draw_undo_redo` | A Pen drag draws, `Z` undoes, `Y` redoes, a right click on the drawing deletes it and `Z` brings it back. |
| `text_note` | A click starts a note, typed text reaches it, `H` stays inert while typing, `Return` places it. |
| `runway_pick` | With the Runway tool (`9`), a click on Sandrift 36's end targets it and a second click clears it, wherever the PC's own mouse sits. |
| `unit_hover` | The pointer on a spawned truck's map icon (`pointer=unit:Hover1`) shows the game's tooltip naming it, and moving off hides it. |
| `map_zoom` | Three wheel notches up zoom the full map in 5% each, one down zooms it back out 5%, read from `map_zoom`. |

The placed note and the runway hover bar have nothing to read back, so they are screenshots for a person, never part of the verdict.

## Get the plugin

The scenarios load the published v0.7.0-beta-1 plugin in the `clean` tier from `.cache/mods/`, which git ignores. From the repo root, in PowerShell:

```powershell
$zip = '.cache/mods/NoMapOverhaul-v0.7.0-beta-1-plugin-only.zip'
New-Item -ItemType Directory -Force '.cache/mods' | Out-Null
Invoke-WebRequest 'https://github.com/baanish/NO-Map-Overhaul/releases/download/v0.7.0-beta-1/NoMapOverhaul-v0.7.0-beta-1-plugin-only.zip' -OutFile $zip
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne 'F81B03FDA678234EA2F2B11A4CEBA00454B1FCEA9EF4B5BA2142BF7CE4785386') { throw 'unexpected download' }
Expand-Archive $zip '.cache/mods/NoMapOverhaul-v0.7.0-beta-1'
```

Then `no-agentic run examples/acceptance/map_overhaul/<name>.scenario.jsonc`.
