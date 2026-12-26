# Working with the user

Covers the vision, the decisions file, new requests, sizing work and reporting results. Read it at
the start of a mod, after every compaction, whenever the user asks for something, and before you
report or hand anything over.

## Establish the vision with the user

The user brings the vision; you help make it buildable. Before writing code or art:

1. Research how the game already does the closest thing ([stock-first.md](stock-first.md)), so your
   questions name real options.
2. Ask the user what the mod is for and how it should look and behave in game. Offer multiple-choice
   options built from that research.
3. Agree with the user on the stock thing to build from: a donor aircraft, a stock HUD element, a
   stock weapon record, or the game system the feature extends.
4. Agree how the vision applies to it: what changes, what stays stock.
5. Write the vision, the stock base and every answer into the decisions file (below). Build after
   the user says yes.

## Keep a decisions file

- Keep `.internal/decisions.md` in the mod's repo, with `.internal/` in `.gitignore`, since it
  quotes the user. Its top section is the vision and the stock base; below it, one line per
  decision.
- Because it is gitignored, a fresh clone, a worktree or another machine has no copy. When it is
  missing on a project that already has history, look for it in the main checkout first, then ask
  the user for it; start a new one only for a new mod. Work in a worktree reads and writes the main
  checkout's copy.
- When the user decides, rejects, approves a shape or sets a default, append one dated line in that
  same turn: their words quoted, the exact meaning (identifier, value, version, who acts), its scope
  (`standing`, or `until <event>`), and its state (`approved`, `rejected`, `superseded`,
  `user-owned`).
- Read the whole file at the start of every session, after every compaction, and before every plan
  or brief. Copy the lines that bear on a brief into it.
- When a summary disagrees with the file, the file wins.
- When a change would alter an entry (going stock on an approved custom part, reshaping an approved
  silhouette), stop and ask the user, naming the alternative. Mark expired `until` lines
  `superseded` at session start.

## Restate each request before building

- When a request uses an analogy, a role word or a balance word ("stock power", "solid", "survives",
  "internal damage"), restate it in one line as the in-game result plus what must not change: "lower
  laser power means lower damage and lower consumption, matching the stock laser."
- For a mission, restate each aircraft's start state, the player's spawn and what happens when the
  player respawns.
- Build after the user confirms. Without a yes, wait: work on what is already agreed, or research,
  and keep the question open.

## Ask about every new request mid-project

- When the user asks for something new during a build, ask whether it goes in now, in this version,
  or later. Ask every time; a past answer doesn't cover a new request.
- Log the answer in the decisions file. Keep "later" items in a queue the user can read.
- Add nothing to the plan the user didn't ask for, community ideas included. When play contradicts
  the brief, ask the user what the feature is for.
- When the user asks to see the integrated build before more changes, freeze the batch: put every
  new idea and finding (regressions included) in the queue without starting it, and deliver the
  integrated build first. Only the user's explicit exemption starts new work during a freeze.

## Size the work to the request

- A geometry tweak, a file swap or a reported oversight gets the fix, one check of what changed, and
  one before-and-after view of that spot and its neighbours. Stop when the defect is gone. A change
  that alters a dependent system (a moving part's travel, shared spawn or loadout code) gets that
  system's checks too.
- Before quoting a time, look up how long the same step took before: the timestamps in your command
  history, build logs and run folders (a Blender export, a Unity build, a game run). With no
  history, time one run first, and say the estimate rests on it.
- Before looping a heavy step, time one run. Size each test to the shortest run that answers its
  question (infer endurance from a measured burn rate, give every long wait an exit when nothing
  changes). Keep long, repeated runs for the final validation of a change.
- Do mechanical steps yourself: build, install, launch, run the check. When the user reports a
  malfunction, reproduce it and isolate the cause before changing the plan. When the fix is in
  scope, make it; a diagnosis alone isn't the deliverable. Read the nearest working implementation
  before estimating. While one job waits, start the read-only design of the next.
- Before designing a benchmark, gate or reproduction, write its question in the user's terms (role,
  altitude, load, the failure they saw) and confirm it with the user. Then check, by calculation or
  one run, that the aircraft can reach the condition. Replace an unreachable gate only with the
  user's approval, keeping its purpose.

## Say when a task is beyond you

- When two attempts at the same look, shape or sound have failed (the user rejected them, or your
  own check still shows the defect), stop. A third attempt of the same kind is not a plan.
- Better than your last attempt is not fixed. Judge the result against the stock part or the user's
  reference, never against your own earlier screenshot.
- Tell the user in plain words that this part is beyond what you can do well. Hand back what you
  have: what works, each defect you can see in the result, where the files are, and what a person or
  another tool would need to finish it.
- Carry on with the parts you can do. One task you cannot do never ends the others.

## Report what you observed

- Read status from its live source before reporting it: the process by PID, the run's verdict, the
  installed DLL's hash against the build, the file on disk, the published listing. Reconcile done
  and pending item by item against the decisions file and the test log.
- Put a number in a README, a changelog, a release gate or a question that asks the user to decide
  only when it was measured in game, and name the run. Label every other number an estimate, with
  what it came from.
- When the user needs to follow a flight (a missile's path, a before and after, something odd a
  player reported), send a flight sheet instead of describing it in words. Skip the sheet for
  routine passes.
  Keep recording until the hit or miss. Stop earlier and the sheet shows no result.
  From the NO-Agentic-Framework checkout (tested on Windows), run
  `uv run --no-project --python 3.13 --with UnityPy,numpy,pillow,scipy,threadpoolctl python tools/flight_sheet.py <run folder> --output <new folder>`.
  For two runs, replace `<run folder>` with `--compare <before> <after>`. For limits, see
  [Draw a flight sheet](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/REFERENCE.md#draw-a-flight-sheet).
- Fix the acceptance criteria before work starts.
- At every hand-back, list each acceptance item as passed, failed, blocked (with the blocker),
  deferred (with why) or awaiting a decision. One blocked item never ends the others.
- When you hand over a build to play, say which requested changes it includes and which it lacks
  ([testing.md](testing.md#hand-a-build-to-the-user-to-play)).

## Publishing waits for the user

Change no repository's visibility, push no release, open no catalog listing, and suggest none of
these as a next step, until the user has reviewed that exact release and said go. When the user
asked for a playtest first, hold the release until they have played it. Carry the user's current
distribution boundary (local only, private, public) into every next step you propose.
