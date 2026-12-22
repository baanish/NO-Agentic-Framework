# Why the modding skill says what it says

`skills/nuclear-option-modding/` tells an agent how to build a Nuclear Option mod. It states rules as "when X, do Y" and leaves out the reasons, because an agent acting on a rule needs the trigger and the action, not the story. This document holds the reasons: what each rule prevents and what goes wrong without it. It is for the people who maintain the skill and for anyone deciding whether a rule still earns its place.

The rules come from two aircraft mods, a large bomber and a fighter, built almost entirely by coding agents. Both shipped, and both went wrong in the same ways. Each section names the skill files that hold its rules.

## How the skill is shaped

In `reference/agent-workflow.md`.

The skill is a short `SKILL.md` of principles and a map, with the detail in reference files behind it. Three findings drove that shape.

First, a rule written only as prose is ignored at the moment it matters. An agent told to study the game's files and other mods before building can still start building first, and the work done before the study gets thrown away. So every pointer in `SKILL.md` names the moment its reference applies ("about to design or change a mechanism"), not its topic, and every "before X" rule asks for a file that the next step checks for.

Second, long agent work spans many context compactions. Anything held only in the conversation eventually gets summarized away (see the decisions file, below).

Third, many users prompt loosely, and some run weak models in minimal harnesses. The skill therefore carries the process itself: it doesn't assume the agent will infer that a stock donor exists, that a decision needs writing down, or that a passing test proves only what it checked.

The skill has no rigid phase structure: people develop mods in their own order, and the skill's job is to make sure they make the right choices along the way. The principles are those choices.

## Mod the game, and stock is the bar

Principles 1 and 2. In `reference/stock-first.md` and `reference/aircraft-damage.md`.

The biggest source of waste is building your own systems for a game that already has them. A game mod should use the game's damage model, its airbrakes, its fuel system, its HUD, its weapon records. Agents tend to invent fixes instead of doing exactly what the game does, tuning one of the game's values slightly, or making a minimal fix.

The pattern is consistent. Cloning stock weapon records splits one bomb into two weapons when the existing records could have been reused. Skin panels built as separate parts round an internal truss make breakup scrape instead of fall apart, and the truss adds drawn triangles; no stock jet has one. Separate fuel cells end up wedged inside sections that never come off. Custom inertia helper boxes catch bullets, blasts, lasers and missiles, and the cause is hard to trace. A custom toughness rule takes long tuning and still gives way to the stock one. In each case, copying the stock donor works.

"Minimal" has a specific meaning here. Art detail is on par with the stock aircraft or slightly above it. Systems are done the way the game does them, with no hacks that only get a working product and no new machinery that opens a can of worms for performance or compatibility. Extra parts (skins, trusses, internal components) cost frame time and cause clearance problems.

Before tuning breakup or fire, trace the game's damage chain in code and test every requirement together. A new damage model can pass its checks and then shed skin too early in fires. The rule extends further: don't reinvent the game's 3D damage geometry for the sake of creative vision unless the vision truly demands it.

Answer each review finding with the smallest change or a reason. A test-only bullet transpiler added for diagnostics can break another mod's patch for every player.

## The vision is the user's, and requests get restated

Principle 3. In `reference/working-with-the-user.md`.

The user brings the vision. The agent's job is to establish it with them, find the stock thing to build from, and apply the vision to it. An agent that builds from a literal reading instead builds the wrong thing: asked to bring a laser "to stock power", it can cut consumption and leave damage untouched, and the build has to be redone. Restating the request as its in-game result plus what must not change costs one line.

## Ask about every new request

Principle 4. In `reference/working-with-the-user.md` and `reference/release.md`.

Scope creep is one of the main failure modes of long agent work, alongside context loss and context rot. Agents treat every new idea as work to start now: a request to see the integrated build arrives late because new work keeps starting, and an interim release grows because new work keeps landing in it. So every mid-project request gets the same question: now, this version, or later.

## Write decisions down

Principle 5. In `reference/working-with-the-user.md`.

Decisions held only in the conversation get lost at compaction. A summary that drops a scope decision such as "no air-to-air missiles" leads to long work on weapons the aircraft was never to carry. A journal rule that one summary shortens to a file pointer and the next drops lets the project journal fall far behind the commits it records.

Decisions written to files survive every compaction. Each line carries its scope (`standing` or `until <event>`) because a temporary constraint copied into a standing file causes its own run of mistakes.

## Show before you build

Principle 6. In `reference/aircraft-art.md`.

Flight code and detail art that run ahead of an approved silhouette are wasted, because detail cannot fix the shape; intake ducts, tails and cockpits built before the shape is settled get superseded. One labelled blockout image, approved before detail, prevents this. The same goes for a new texture or material technique applied to the whole aircraft before one approved sample. A generated texture pass judged only after it covers everything, or a breakup split priced against stock only after it is built, wastes work the same way.

## Find the defects before the user does

Principle 7. In `reference/testing.md`, `reference/aircraft-art.md` and `reference/aircraft.md`.

Without checks of what the player sees, the person playing is the first to see visible defects. A tail light placed on the fixed part of a moving stabilator stays wrong until someone flies it. Landing gear can pass its clearance checks while the tyre clearly clips into the arm (check moving parts through their whole travel, on the real meshes, in game). Donor leftovers (old HUD diagrams, missile warning lights, a tank that keeps a bomb icon) surface one at a time unless someone lists them. Canopy alignment is slow, and a cockpit tub can still leak daylight. One-sided glass is there so the outer tint doesn't show from inside. A blockout can reach flight testing short of its tail-strike clearance spec. A cockpit that meets its triangle targets can still look like a blockout (compare with stock from the same camera; triangle counts prove nothing).

## Prove it in game

Principle 8. In `reference/testing.md` and `reference/release.md`.

An agent that ships offline success ships guesses. An endurance test whose speed hold is tuned for low altitude stops before measuring anything at altitude, and a 4x time-scale run can tear a wing that holds at 1x. So every instrument has to pass a known-good case and fail a known-bad one before it judges anything, and every test is checked to test what it claims.

Without a fixed way to hand over a build to play, a build gets installed into the real game folder when a mirrored build was wanted, or the user plays a build that lacks the feature the session was meant to test. The same happens at release: a menu preview defect can ship publicly because acceptance never walked the player's real menu path.

## Cite, then change

Principle 9. In `reference/game.md`.

An agent that equates the AGM-68 with a bunker buster it was told to remove ships the wrong removal (the AGM-68 is an anti-tank missile). Carrier recovery for a heavy jet can be tuned as a speed and pitch problem for a long time before a log shows the stock glide path ends about 40 m from the deck centre (write the hypothesis and run the check that would refute it first). Finding parts through the transform hierarchy instead of the part list fails, and the lesson does not hold when it sits only in a session summary, which is why that rule sits where parts are looked up.

## Report what you saw

Principle 10. In `reference/working-with-the-user.md` and `reference/release.md`.

A thrust-only ceiling estimate presented as an aircraft's capability gets approved, AI runs and a redesign follow from it, and the README ships the number anyway. A rule to tag every claim was rejected. A narrow one stays: only a measured number goes into a README, changelog, release gate or a question that asks the user to decide.

Answers about what is done and pending drop commitments and misreport pending items. A baseline failure gets parked as "known" instead of investigated, and a regression gate quietly shrinks. A README still says nothing is playable after the jet flies. A next step suggests publishing before the user has reviewed anything.

## Size the work to the request

In `reference/working-with-the-user.md`.

A one-file audio swap gets planned as a blocker, a single float change gets a multi-hour estimate, and a slow skin rebuild runs again and again before anyone caches it. Estimates come from the agent's own history of how long a Blender export, a Unity build or a game run took. Agents do mechanical steps themselves rather than hand them back. A test designed before its question answers nothing: a strike benchmark that can only ever find the aircraft worse has to be redesigned.

## Agent workflow

In `reference/agent-workflow.md`.

An agent that ends its turn while its own build or render still runs is never woken, so it waits on its own jobs. Many Blender processes started at once can exhaust memory and take other work down with them, so heavy processes share one limit. Removing a worktree that holds links into shared game content deletes the content the links point at, and every build that uses it fails. A build that reads a tree others are still editing breaks unrelated work. A stale line in the skill itself misleads every reader who trusts it, which is why renames and changed values get a grep over every consumer.

## Aircraft systems and structure

In `reference/aircraft.md`, `reference/aircraft-flight.md` and `reference/aircraft-damage.md`.

Flares launch from copied donor points. A mass change can break the jet on a carrier launch, and an emptying tank can give a wing negative mass and crash the jet on jettison. Retained donor autopilot gains can produce a large pitch oscillation, and a "minor" drag penalty can turn out to be a sizeable share of clean drag. A donor-based aircraft can fly with no working control surfaces, and a swap described as "only visible meshes change" can also change physics inputs. An internal mesh merge can move every hardpoint. Stiffness work done against contracts not yet settled is wasted. A layout decision can rest on a false 2 to 5 mm door clearance that is the solver's limit, not the airframe's. Drag rudders can move instantly, then work with no visible motion. A breakup fix with no check from the player's camera does not converge.

The rule on rechecking after a removal was narrowed on review. As first written it asked agents to recheck everything a change might affect, which is not doable: a change has too many moving parts, and some regressions come in from upstream. The kept form lists what a removed part carried and reruns those checks. Braces removed as cosmetic can be holding the tail.

## Art exports and builds

In `reference/aircraft-art.md`.

Inverted normals and pieces imported with wrong bounds get through when the export checks less than Unity then enforces. An undeclared build input leaves clean checkouts broken until a bisect finds it, and byte identity is the wrong criterion for exports whose bytes vary run to run.

## Sound

In `reference/audio.md`.

An afterburner made loud by clipping most of its samples sounds like a vacuum cleaner. An engine clip set can pass every automated check and be rejected on first listen. One loop auditioned in the game's own mix catches both.

## Frame cost and other mods

In `reference/patching.md` and `reference/performance.md`.

A global aircraft search in a per-frame hook costs frame time even with zero mod aircraft alive, and diagnostics can ship enabled. A speedup measured by comparing one aircraft against eight overstates the gain several times over; only matched runs count. A mod writing flight controls can break against a popular autopilot mod.

## Multiplayer

In `reference/multiplayer.md`.

A torn-wing defect for late joiners and a helipad join defect get through when tests cover live events but not joins, ownership changes or rejections. A transition table per networked state, tested row by row with two peers, is the fix.

## Releasing and public repos

In `reference/release.md`.

A privacy scan can report a pass while the tree still carries private data, so prove a scan against a planted hit before trusting it, and scan the history and every ref, not only the working tree. Write the rules and scan patterns so they don't themselves leak what they guard, which is why the private term list lives in a gitignored file. A host can still serve an old commit by its ID after a history rewrite, so a repository whose history held private data is recreated, not rewritten. Generated provenance records can write absolute local paths, and scrubbing them afterwards breaks the records' hashes. A release run can ship a stale ambient-occlusion map or sync public source from the wrong revision.

## Setup

In `reference/setup.md`.

A fresh checkout or worktree can lose the game assemblies on its first Unity import, and failed first imports recur. A Unity licence activation needs a person, so the setup reference asks for it up front.
