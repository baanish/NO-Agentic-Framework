# Agent workflow

Covers how an agent runs long jobs, parallel work, reviews, renames and cleanup. Read it before
starting a build, export, render or game run, before splitting work across agents or jobs, before a
rename, when asked to pause, and before deleting anything.

## Wait for your own jobs

- When you start a build, export, render, scan or game run, keep your turn open and wait on the PID
  you launched until the first of: its success marker, its exit, a failure or crash line in its log,
  or a deadline you stated. Then read the exit code and the outputs before moving on.
- Run one waiter per job, matched by PID, never by process name. A background launch, a queued slot
  or "waiting for it" is not a finished task: nothing wakes a turn that has ended.
- Split a long build-and-capture job into checkpointed stages that each fit your shell's background
  time limit. Watch the tool's progress log; investigate an import that makes no progress instead of
  letting it block everything after it.
- Run every heavy local process (Blender, a Unity batch build, the game) through one slot limit for
  the whole machine, sized to its RAM and cores, at below-normal priority. One game per machine.
  Editing and narrow probes may run in parallel; heavy steps queue.
- Before making a wrapper mandatory (a slot limit, a remote runner), pass it a real production
  command line (script flags such as `--out`, the `--` separator, long paths with spaces) and
  compare the arguments the tool received with the ones you sent.

## Make each "before X" step leave a file

When a step must happen before another (research before detail work, a writing pass before release,
cleanup before hand-back), make it produce a file the next step checks for: the stock precedent per
system in the decisions file, a test-log entry per checkpoint, a release checklist with the writing
pass and cleanup on it. The later step starts only when that file exists.

## Parallel work

- When more than one agent or job edits a repo, build only from a committed snapshot or a worktree
  nobody else writes. Stage your own paths by name and read the staged diff before committing. Never
  reset, relink or rewrite a tree another job is using.
- Before fanning out work, map each gate to the files and outputs that make it pass. Give every
  shared file, helper module and output (a material, an atlas, an export) exactly one owner, and
  keep each producer in the same package as the consumer its gate needs.
- Pin the input revision (commit and export hashes) in every brief. Before accepting a result,
  rebase it on the current main branch, regenerate derived exports there and rerun its gates.
- Freeze geometry and UV layout before final bakes, renders and before-and-after media. Stop renders
  of replaced geometry by PID.
- Build a shared foundation first, then add one feature at a time on top.

## Reviews

- For a code change, get a review in a fresh session told to find bugs, on a fixed commit, pointed
  at the decompiled game. Reproduce each finding in game before fixing it; answer the rest with a
  reason. Budget follow-up rounds for code; a spot fix gets a spot check
  ([working-with-the-user.md](working-with-the-user.md#size-the-work-to-the-request)).
- For anything visual the user will judge (art, a HUD element, a cockpit panel), run the blind check
  first: each close crop goes to a fresh session with only what it is supposed to be
  ([aircraft-art.md](aircraft-art.md#blind-check-before-the-user-sees-art)).
- Run every review you were asked for and let a slow reviewer finish. A review that never wrote its
  output failed: report it as failed.
- Static review doesn't find runtime collisions with the game. Test in game too.

## Renames and changed values

- When a change splits, merges, renames or removes parts, or changes a design value, version,
  material or naming rule, grep every check, test, selector, name list, generated output, doc, gate,
  brief and README for the old name or value. Fix or delete each hit in the same change.
- Run renames through a script named in the commit message. Remove the script if a rerun would
  rewrite identifiers kept on purpose.
- Reject duplicate part and weapon names when they are authored. Have the build list its required
  checks from one registry, so a check that stopped running fails the build.
- When a check selects parts by name prefix, assert that it found at least one, so a rename can't
  empty it.

## Pause and shutdown

When the user asks you to pause or free the machine: have each worker wind down, stop every heavy
process you own on every machine by PID, check by PID that they and any game have exited and that
the framework restored the install, and only then say the machine is free. Cancelling a task does
not stop the processes it started.

When a worker or a job is cancelled, restarted or stops on an error, check its PIDs, its partial
outputs and its last completed stage, then resume from that stage. Never relaunch heavy work that is
still running or already finished.

## Clean up after yourself

- When a worker's result is merged, copy what is still needed (review images included) into the main
  checkout and check the copies, then remove its worktree and delete captures no report cites.
- Before deleting anything, list what each target is: tracked in git, a junction or symlink into
  shared game content (remove the link alone, first), or an input a reader or manifest still uses.
  Delete only what you created.
- Check free disk space before cloning or building.
