# Install the modding skill

`skills/nuclear-option-modding/` in this repo is an agent skill: a folder with a `SKILL.md` entry file, reference files it points to, and scripts. It teaches a coding agent how to build, test and release Nuclear Option mods, and it sends the agent to this framework for every test in the game. An agent only uses a skill that sits where the agent looks for skills, so it has to be copied there once.

This page is for a person. If your agent could not install the skill itself, do it here.

## The quick way

From this repo's root, in PowerShell 7:

```
pwsh -File tools/Install-Skill.ps1
```

That copies the skill for every agent it finds on your PC, for use in every project. Start a new agent session afterwards. Run the same command again after you pull this repo: it replaces its earlier copy with the new one. Each copy it makes holds a `.installed-by-no-agentic` file naming the installer and the commit it copied, and no path, so a copy in a mod's repo carries nothing about your PC; the script replaces only a folder that holds one. A `nuclear-option-modding` folder without it (one you copied by hand, or one another tool manages) is left alone and the script stops: move that folder away and run again, or pass `-Force` to replace it. The script refuses any target inside a checkout of this repo, by any path (a link or a SUBST drive included), since replacing a copy there would delete the skill's source.

To install it into one mod's repo instead, so it travels with that repo:

```
pwsh -File tools/Install-Skill.ps1 -Project <your mod's repo>
```

## Where each agent looks

The skill's format (a folder holding `SKILL.md`) is the open Agent Skills format, which most coding agents read. Only the folder differs.

| Agent | For you, in every project | In one repo |
| --- | --- | --- |
| Claude Code | `~/.claude/skills/nuclear-option-modding/` | `<repo>/.claude/skills/nuclear-option-modding/` |
| Codex (CLI, IDE extension, the ChatGPT desktop app) | `~/.agents/skills/nuclear-option-modding/` | `<repo>/.agents/skills/nuclear-option-modding/` |
| Gemini CLI | `~/.agents/skills/nuclear-option-modding/` (or `~/.gemini/skills/`) | `<repo>/.agents/skills/nuclear-option-modding/` (or `.gemini/skills/`) |
| Cursor, OpenCode, Pi and other agents that read `.agents/skills` | `~/.agents/skills/nuclear-option-modding/` | `<repo>/.agents/skills/nuclear-option-modding/` |

`~` is your user folder, `C:\Users\<you>` on Windows. The script's `-Agent claude` fills only the first row and `-Agent agents` only the shared `.agents/skills` folder. For an agent with a skills folder of its own that is not in the table, pass that folder: `pwsh -File tools/Install-Skill.ps1 -Path <skills folder>`. Pass the folder that will hold `nuclear-option-modding`, not that folder itself, and leave out `-Agent`, which `-Path` replaces. Its documentation says where it looks; search it for "skills".

## By hand

Copy the whole folder, keeping its name, so that `SKILL.md` ends up directly inside `nuclear-option-modding`. From this repo's root, in PowerShell 7, these create the skills folder if it is missing and put the new copy in place of an earlier one:

```
$skills = "$HOME/.claude/skills"
New-Item -ItemType Directory -Force -Path $skills | Out-Null
if (Test-Path -LiteralPath "$skills/nuclear-option-modding") { Move-Item -LiteralPath "$skills/nuclear-option-modding" -Destination "$skills/../nuclear-option-modding.backup-$(Get-Date -Format yyyyMMdd-HHmmss)" }
Copy-Item -Recurse -LiteralPath skills/nuclear-option-modding -Destination "$skills/nuclear-option-modding"
```

An existing `nuclear-option-modding` folder is moved, not deleted, to `nuclear-option-modding.backup-<date>-<time>` next to the skills folder (outside it, so the agent does not load the old copy as a second skill); delete the backup once you no longer need it. Without the `Move-Item`, a second `Copy-Item` puts the new copy inside the old one. A folder nested one level too deep (`.../nuclear-option-modding/nuclear-option-modding/SKILL.md`) is not found, and most agents print no warning.

A copy made by hand has no `.installed-by-no-agentic` file, so `tools/Install-Skill.ps1` will not replace it: keep updating it by hand, or delete it once and let the script install its own copy.

## An agent with no skills

Any agent that reads an `AGENTS.md` can still use the skill. Put this line in the `AGENTS.md` of your mod's repo, with the path to your checkout of this repo:

```
Before any work on this mod, read <path to NO-Agentic-Framework>/skills/nuclear-option-modding/SKILL.md and follow it. Open each reference it names when its line applies.
```

The same sentence works as the first message of a session.

## Check that it loaded

Start a new session and ask the agent which skills it has, or ask it to start a Nuclear Option mod and watch whether it reads `SKILL.md` first. In Claude Code, `/skills` lists them; in Codex, `/skills` or `$nuclear-option-modding`.

## Keep the checkout

The skill is not complete on its own. Its references send the agent to this repo for the test tool (`no-agentic`, installed by `tools/Install-Local.ps1`) and for the framework's docs. Keep this checkout on the PC, and tell the agent where it is if it asks.

## Remove it

Delete the `nuclear-option-modding` folder from each skills folder it was copied to; the `.installed-by-no-agentic` file inside goes with it. The script printed each folder it installed (`installed <path>`), and every copy it made holds that file.
