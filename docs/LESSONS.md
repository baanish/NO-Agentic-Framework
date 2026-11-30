# Why the modding skill says what it says

`skills/nuclear-option-modding/` tells an agent how to build a Nuclear Option mod. It states rules as "when X, do Y" and leaves out the reasons, because an agent acting on a rule needs the trigger and the action, not the story. This document holds the reasons: what each rule prevents and what goes wrong without it. It is for the people who maintain the skill and for anyone deciding whether a rule still earns its place.

## Where the rules came from

The rules come from a retrospective of two aircraft mods, a large bomber and a fighter, built almost entirely by coding agents. Both shipped, and both went wrong in the same ways. The retrospective turned the recurring detours into candidate rules, and the author who directed both builds accepted, edited or rejected each one; the accepted rules are the skill.

Rule ids (`M01` to `M121`) trace each claim below to the retrospective's rule list. The ids are not contiguous because some candidates were rejected, merged, or belong to other documents: rules for the framework itself live in the framework's code, `AGENTS.md` and `docs/WRITING-SCENARIOS.md`. The table at the end says where each accepted rule lives in the skill.

## How the skill is shaped

The skill is a short `SKILL.md` of principles and a map, with the detail in reference files behind it. Three findings drove that shape.

First, a rule written only as prose is ignored at the moment it matters. An agent told to study the game's files and other mods before building can still start building first, and the work done before the study gets thrown away. So every pointer in `SKILL.md` names the moment its reference applies ("about to design or change a mechanism"), not its topic, and every "before X" rule asks for a file that the next step checks for (M107).

Second, long agent work spans many context compactions. Anything held only in the conversation eventually gets summarized away (see the decisions file, below).

Third, many users prompt loosely, and some run weak models in minimal harnesses. The skill therefore carries the process itself: it doesn't assume the agent will infer that a stock donor exists, that a decision needs writing down, or that a passing test proves only what it checked.

The skill has no rigid phase structure: people develop mods in their own order, and the skill's job is to make sure they make the right choices along the way. The principles are those choices.

## Mod the game, and stock is the bar

Principles 1 and 2; rules M04, M38 and M54.

The biggest source of waste is building your own systems for a game that already has them. A game mod should use the game's damage model, its airbrakes, its fuel system, its HUD, its weapon records. Agents tend to invent fixes instead of doing exactly what the game does, tuning one of the game's values slightly, or making a minimal fix.

The pattern is consistent. Cloning stock weapon records splits one bomb into two weapons when the existing records could have been reused. Skin panels built as separate parts round an internal truss make breakup scrape instead of fall apart, and the truss adds drawn triangles; no stock jet has one. Separate fuel cells end up wedged inside sections that never come off. Custom inertia helper boxes catch bullets, blasts, lasers and missiles, and the cause is hard to trace. A custom toughness rule takes long tuning and still gives way to the stock one. In each case, copying the stock donor works.

"Minimal" has a specific meaning here. Art detail is on par with the stock aircraft or slightly above it. Systems are done the way the game does them, with no hacks that only get a working product and no new machinery that opens a can of worms for performance or compatibility. Extra parts (skins, trusses, internal components) cost frame time and cause clearance problems.

M38 adds the damage case: before tuning breakup or fire, trace the game's damage chain in code and test every requirement together. A new damage model can pass its checks and then shed skin too early in fires. The rule extends further: don't reinvent the game's 3D damage geometry for the sake of creative vision unless the vision truly demands it.

M54 covers review findings: answer each with the smallest change or a reason. A test-only bullet transpiler added for diagnostics can break another mod's patch for every player.

## The vision is the user's, and requests get restated

Principle 3; rule M13 and the vision decision.

The user brings the vision. The agent's job is to establish it with them, find the stock thing to build from, and apply the vision to it. An agent that builds from a literal reading instead builds the wrong thing: asked to bring a laser "to stock power", it can cut consumption and leave damage untouched, and the build has to be redone. Restating the request as its in-game result plus what must not change costs one line.

## Ask about every new request

Principle 4; rule M70, with M71 at release time.

Scope creep is one of the main failure modes of long agent work, alongside context loss and context rot. Agents treat every new idea as work to start now: a request to see the integrated build arrives late because new work keeps starting, and an interim release grows because new work keeps landing in it. So every mid-project request gets the same question: now, this version, or later.

## Write decisions down

Principle 5; rule M05.

Decisions held only in the conversation get lost at compaction. A summary that drops a scope decision such as "no air-to-air missiles" leads to long work on weapons the aircraft was never to carry. A journal rule that one summary shortens to a file pointer and the next drops lets the project journal fall far behind the commits it records.

Decisions written to files survive every compaction. Each line carries its scope (`standing` or `until <event>`) because a temporary constraint copied into a standing file causes its own run of mistakes.

## Show before you build

Principle 6; rule M01, with M10 folded in.

Flight code and detail art that run ahead of an approved silhouette are wasted, because detail cannot fix the shape; intake ducts, tails and cockpits built before the shape is settled get superseded. One labelled blockout image, approved before detail, prevents this. The folded M10 case: a new texture or material technique applied to the whole aircraft before one approved sample. A generated texture pass judged only after it covers everything, or a breakup split priced against stock only after it is built, wastes work the same way.

## Find the defects before the user does

Principle 7; rules M03, M02, M06, M07, M32, M44, M43, M48, M66 and M91.

Without checks of what the player sees, the person playing is the first to see visible defects. A tail light placed on the fixed part of a moving stabilator stays wrong until someone flies it. Landing gear can pass its clearance checks while the tyre clearly clips into the arm (M02: check moving parts through their whole travel, on the real meshes, in game). Donor leftovers (old HUD diagrams, missile warning lights, a tank that keeps a bomb icon) surface one at a time unless someone lists them (M06). Canopy alignment is slow, and a cockpit tub can still leak daylight (M07); M07 also asks for one-sided glass so the outer tint doesn't show from inside. A blockout can reach flight testing short of its tail-strike clearance spec (M32). A cockpit that meets its triangle targets can still look like a blockout (M48: compare with stock from the same camera; triangle counts prove nothing).

## Prove it in game

Principle 8; rules M30 and M40, and M46 at release.

An agent that ships offline success ships guesses. An endurance test whose speed hold is tuned for low altitude stops before measuring anything at altitude, and a 4x time-scale run can tear a wing that holds at 1x. M30 asks that every instrument pass a known-good case and fail a known-bad one before it judges anything, and more generally that a test is checked to test what it claims.

M40 is the handoff of a build for the user to play. Without it, a build gets installed into the real game folder when a mirrored build was wanted, or the user plays a build that lacks the feature the session was meant to test. M46 is the release-time version: a menu preview defect can ship publicly because acceptance never walked the player's real menu path.

## Cite, then change

Principle 9; rules M12, M08 and M118.

An agent that equates the AGM-68 with a bunker buster it was told to remove ships the wrong removal (the AGM-68 is an anti-tank missile). Carrier recovery for a heavy jet can be tuned as a speed and pitch problem for a long time before a log shows the stock glide path ends about 40 m from the deck centre (M08: write the hypothesis and run the check that would refute it first). Finding parts through the transform hierarchy instead of the part list fails, and the lesson does not hold when it sits only in a session summary (M118), which is why that rule sits where parts are looked up.

## Report what you saw

Principle 10; rules M22 (kept narrow), M23, M77, M20 and M101.

A thrust-only ceiling estimate presented as an aircraft's capability gets approved, AI runs and a redesign follow from it, and the README ships the number anyway. The broad form of M22 (tag every claim) was rejected; the narrow one stays: only a measured number goes into a README, changelog, release gate or a question that asks the user to decide.

M23 is for done-and-pending answers, which drop commitments and misreport pending items. M77 is for a baseline failure parked as "known" instead of investigated, and for a regression gate that quietly shrinks. M20 is for a README that still says nothing is playable after the jet flies. M101 is for a next step that suggests publishing before the user has reviewed anything.

## Size the work to the request

Rules M17 (with M11 folded in), M49 and M86.

A one-file audio swap gets planned as a blocker, a single float change gets a multi-hour estimate, and a slow skin rebuild runs again and again before anyone caches it. M17 says where estimates should come from: the agent's own history of how long a Blender export, a Unity build or a game run took. M49 asks agents to do mechanical steps themselves rather than hand them back. M86 covers tests designed before their question: a strike benchmark that can only ever find the aircraft worse answers nothing until it is redesigned.

## Agent workflow

Rules M56, M69, M90, M83, M85, M82, M34, M53, M74 and M107.

An agent that ends its turn while its own build or render still runs is never woken, so it waits on its own jobs (M56). Many Blender processes started at once can exhaust memory and take other work down with them, so heavy processes share one limit (M90). Removing a worktree that holds links into shared game content deletes the content the links point at, and every build that uses it fails (M34). A build that reads a tree others are still editing breaks unrelated work (M83). A stale line in the skill itself misleads every reader who trusts it, which is why renames and changed values get a grep over every consumer (M74).

## Aircraft systems and structure

Rules M33 (narrowed), M36, M41, M42, M45, M63, M64, M80, M93 and M102.

Flares launch from copied donor points (M41). A mass change can break the jet on a carrier launch, and an emptying tank can give a wing negative mass and crash the jet on jettison (M42). Retained donor autopilot gains can produce a large pitch oscillation, and a "minor" drag penalty can turn out to be a sizeable share of clean drag (M45). A donor-based aircraft can fly with no working control surfaces, and a swap described as "only visible meshes change" can also change physics inputs (M64). An internal mesh merge can move every hardpoint (M80). Stiffness work done against contracts not yet settled is wasted (M93). A layout decision can rest on a false 2 to 5 mm door clearance that is the solver's limit, not the airframe's (M63). Drag rudders can move instantly, then work with no visible motion (M36). A breakup fix with no check from the player's camera does not converge (M102).

M33 was narrowed on review. As first written it asked agents to recheck everything a change might affect, which is not doable: a change has too many moving parts, and some regressions come in from upstream. The kept form lists what a removed part carried and reruns those checks. Braces removed as cosmetic can be holding the tail.

## Art exports and builds

Rules M59 and M76.

Inverted normals and pieces imported with wrong bounds get through when the export checks less than Unity then enforces (M59). An undeclared build input leaves clean checkouts broken until a bisect finds it, and byte identity is the wrong criterion for exports whose bytes vary run to run (M76).

## Sound

Rule M15.

An afterburner made loud by clipping most of its samples sounds like a vacuum cleaner. An engine clip set can pass every automated check and be rejected on first listen. One loop auditioned in the game's own mix catches both.

## Frame cost and other mods

Rules M65, M100 and M72.

A global aircraft search in a per-frame hook costs frame time even with zero mod aircraft alive, and diagnostics can ship enabled (M65). A speedup measured by comparing one aircraft against eight overstates the gain several times over; only matched runs count (M100). A mod writing flight controls can break against a popular autopilot mod (M72).

## Multiplayer

Rule M79.

A torn-wing defect for late joiners and a helipad join defect get through when tests cover live events but not joins, ownership changes or rejections. A transition table per networked state, tested row by row with two peers, is the fix.

## Releasing and public repos

Rules M26 (with M28 merged), M50, M55, M71, M96, M109, and the public half of M110.

A privacy scan can report a pass while the tree still carries private data, so prove a scan against a planted hit before trusting it, and scan the history and every ref, not only the working tree. Write the rules and scan patterns so they don't themselves leak what they guard, which is why the private term list lives in a gitignored file (M26). A host can still serve an old commit by its ID after a history rewrite, so a repository whose history held private data is recreated, not rewritten (M50). Generated provenance records can write absolute local paths, and scrubbing them afterwards breaks the records' hashes (M96). A release run can ship a stale ambient-occlusion map or sync public source from the wrong revision (M109).

## Setup

Rule M60.

A fresh checkout or worktree can lose the game assemblies on its first Unity import, and failed first imports recur. A Unity licence activation needs a person, so the setup reference asks for it up front.

## One-off harness and tooling slips

Rule M106, which is rationale only and has no rule in the skill.

Some detours were one-off slips in the tools around the work, with no shared lesson for a mod builder. They are recorded here so nobody turns them into rules.

## Where each rule lives

Paths are relative to `skills/nuclear-option-modding/`; `LESSONS.md` is this file. Every accepted rule has exactly one row, and every row's section exists; a maintainer can check both against the retrospective's rule list with a short script.

| Rule | Lives in | Note |
| --- | --- | --- |
| M01 | reference/aircraft-art.md#approve-the-shape-before-detail | |
| M02 | reference/aircraft-art.md#moving-parts-through-their-whole-travel | |
| M03 | reference/testing.md#check-what-the-player-sees | |
| M04 | reference/stock-first.md#find-the-stock-precedent-before-designing | summarized as principle 1 |
| M05 | reference/working-with-the-user.md#keep-a-decisions-file | summarized as principle 5 |
| M06 | reference/aircraft.md#starting-from-a-donor-prefab | |
| M07 | reference/aircraft-art.md#cockpit-and-canopy | |
| M08 | reference/game.md#logs-and-diagnosis | |
| M10 | reference/aircraft-art.md#approve-the-shape-before-detail | folded into M01 |
| M11 | reference/working-with-the-user.md#size-the-work-to-the-request | folded into M17 |
| M12 | reference/game.md#reading-the-game | summarized as principle 9 |
| M13 | reference/working-with-the-user.md#restate-each-request-before-building | summarized as principle 3 |
| M15 | reference/audio.md#one-loop-in-the-games-mix-before-the-set | |
| M17 | reference/working-with-the-user.md#size-the-work-to-the-request | |
| M20 | reference/release.md#public-docs | |
| M22 | reference/working-with-the-user.md#report-what-you-observed | narrow form |
| M23 | reference/working-with-the-user.md#report-what-you-observed | |
| M26 | reference/release.md#public-repo-hygiene | |
| M28 | reference/release.md#public-repo-hygiene | merged into M26 |
| M30 | reference/testing.md#keep-tests-honest | |
| M32 | reference/aircraft-art.md#the-envelope-with-every-loadout | |
| M33 | reference/aircraft.md#order-of-work | narrowed |
| M34 | reference/agent-workflow.md#clean-up-after-yourself | |
| M36 | reference/aircraft-flight.md#control-surfaces-and-mechanisms-0342 | |
| M38 | reference/aircraft-damage.md#trace-the-damage-chain-before-tuning-it | |
| M40 | reference/testing.md#hand-a-build-to-the-user-to-play | the skill's half; the command is the framework's |
| M41 | reference/aircraft.md#starting-from-a-donor-prefab | |
| M42 | reference/aircraft-damage.md#mass-centre-of-gravity-and-joints | |
| M43 | reference/aircraft-art.md#review-images | |
| M44 | reference/aircraft-art.md#internals | |
| M45 | reference/aircraft.md#starting-from-a-donor-prefab | |
| M46 | reference/release.md#release-pass-the-players-real-path | |
| M48 | reference/aircraft-art.md#match-stock-detail-by-comparison | |
| M49 | reference/working-with-the-user.md#size-the-work-to-the-request | |
| M50 | reference/release.md#public-repo-hygiene | |
| M53 | reference/agent-workflow.md#pause-and-shutdown | |
| M54 | reference/stock-first.md#answer-findings-with-the-smallest-change | |
| M55 | reference/release.md#public-docs | |
| M56 | reference/agent-workflow.md#wait-for-your-own-jobs | |
| M59 | reference/aircraft-art.md#exports-and-builds | |
| M60 | reference/setup.md#bootstrap-a-fresh-checkout-or-another-build-machine | |
| M63 | reference/aircraft.md#order-of-work | |
| M64 | reference/aircraft.md#starting-from-a-donor-prefab | |
| M65 | reference/patching.md#hooks | |
| M66 | reference/aircraft-art.md#materials-liveries-and-markings | |
| M69 | reference/agent-workflow.md#wait-for-your-own-jobs | |
| M70 | reference/working-with-the-user.md#ask-about-every-new-request-mid-project | |
| M71 | reference/release.md#packaging | |
| M72 | reference/patching.md#flight-controls-and-other-control-mods | |
| M74 | reference/agent-workflow.md#renames-and-changed-values | |
| M76 | reference/aircraft-art.md#exports-and-builds | |
| M77 | reference/working-with-the-user.md#report-what-you-observed | |
| M79 | reference/multiplayer.md#networked-state-a-mod-changes | |
| M80 | reference/aircraft-damage.md#frames-origins-and-the-floating-origin | |
| M82 | reference/agent-workflow.md#parallel-work | |
| M83 | reference/agent-workflow.md#parallel-work | |
| M85 | reference/agent-workflow.md#parallel-work | |
| M86 | reference/working-with-the-user.md#size-the-work-to-the-request | |
| M90 | reference/agent-workflow.md#wait-for-your-own-jobs | |
| M91 | reference/aircraft-art.md#bakes-and-seams | |
| M93 | reference/aircraft.md#order-of-work | |
| M96 | reference/release.md#public-repo-hygiene | |
| M100 | reference/performance.md#any-other-comparison | |
| M101 | reference/working-with-the-user.md#publishing-waits-for-the-user | summarized as principle 10 |
| M102 | reference/aircraft-damage.md#model-the-breakup-the-way-stock-jets-do | |
| M106 | LESSONS.md#one-off-harness-and-tooling-slips | rationale only |
| M107 | reference/agent-workflow.md#make-each-before-x-step-leave-a-file | also the trigger wording of `SKILL.md` |
| M109 | reference/release.md#packaging | |
| M110 | reference/release.md#public-repo-hygiene | the publishing half; the tool half is the framework's |
| M113 | reference/aircraft-flight.md#live-tuning-write-paths-and-lifecycles-0342 | |
| M118 | reference/game.md#reading-the-game | |
