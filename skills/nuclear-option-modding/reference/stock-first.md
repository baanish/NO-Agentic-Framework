# Stock first

Covers finding how the game already does something and building your feature that way. Read it
before you design or change any mechanism, part, display, weapon, damage behaviour or fix, and
before you answer a review finding.

## Find the stock precedent before designing

Before designing a mechanism, mount, cockpit warning, HUD marker, weapon record, part split,
collider, joint, inertia helper, damage rule or fix:

1. Find the stock thing that already does it, chosen by the behaviour you need, not by looks.

   | You are building | Look in |
   | --- | --- |
   | An aircraft part, mechanism, collider, joint or damage behaviour | The donor aircraft's prefab in the asset export (`GameObject/<Aircraft>.prefab`), then the stock aircraft that has the mechanism (airbrakes, swing wing, tilt wing, hook) |
   | A HUD, map or cockpit element | The stock element's class in the decompile and its prefab; clone it ([ui.md](ui.md#cloning-the-games-ui)) |
   | A weapon or mount | The stock weapon record and mount assets in `MonoBehaviour/`; reuse the record and its mount hardware |
   | A behaviour change | The game method that already makes the decision, and where its callers converge ([patching.md](patching.md#hooks)) |
   | A real-world feature on a real aircraft | The reference aircraft's hardware, then the stock part closest to it |

2. Read its serialized setup and its update path in the decompile. Cite `file:line` in your notes.
3. Write the precedent into the decisions file, one line per system: "gear doors: stock
   `LandingGear.GearDoor`, as on the Revoker."
4. Copy it: same structure, same components, same values. When the result needs to differ, first
   tune one of the game's own values slightly, then try the smallest fix that keeps the game's
   mechanism.
5. A departure from stock needs a written reason naming the stock behaviour that cannot meet the
   vision, and the user's yes, before you build it.

## What "minimal" means

- Art detail is on par with the stock aircraft or slightly above it, judged side by side in game
  ([aircraft-art.md](aircraft-art.md#match-stock-detail-by-comparison)).
- Systems are done the way the game does them. No new system where the game has one: damage models,
  airbrakes, fuel, gear, HUD and other parts shared by most aircraft stay stock.
- No separate skins, trusses, internal shells or internal components when the stock aircraft builds
  that area as one part with the skin on it. Extra parts cost frame time and cause clearance and
  breakup bugs.
- No production machinery in a prototype: cutting 2,400 of 7,500 lines from one mod changed no
  behaviour.
- No hack that only gets a working product: no global patch to cover one aircraft, no custom
  multiplier to hide a wrong setup, no workaround that needs a paragraph to justify.

## Answer findings with the smallest change

- Answer each review finding with the smallest data change, a focused test, or a reason it doesn't
  apply.
- Fix a gameplay or robustness finding only when a real player at realistic settings would hit it.
  Decline the rest on the comment with a one-line reason and resolve the thread. Never add a timing
  gate, floor or guard just to satisfy a reviewer.
- The exception is NO-Agentic-Framework itself: agents drive it, so robustness findings on the
  framework stay in scope.
- Add runtime state, networking or patches only for a failure you reproduced in game.
- Offer the correct fix before a quick workaround, and say which is which.
- A diagnostic patch follows the rule in [patching.md](patching.md#working-beside-other-mods).
