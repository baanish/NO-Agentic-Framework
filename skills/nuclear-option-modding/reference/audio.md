# Audio

Covers engine, gun and effect sounds for aircraft, vehicles and equipment. Read it before you
source, make or replace any sound.

## Start from the stock sounds

- Inventory the donor's sounds and the stock hooks before making any. Stock engines use an
  RPM-pitched loop plus a per-engine roar, low-passed in the cockpit.
- Stock hooks cover gear, tyres, speed brake, canopy jettison, scrape and flares. There is none for
  flaps, slats, doors, nozzles or opening the canopy: a sound there needs a mod hook.
- Unity clamps `AudioSource.volume` at 1. To make a sound louder than that, add a second source on a
  child object.
- A gear clip must outlast the slowest gear leg's travel.

## Gun sounds

A `Gun` picks how it sounds by counting the `AudioSource`s on its own GameObject
(`Gun.cs:374-391, 536-586`, 0.35.3). It plays one of two ways, and the clips must match the count:

| Sources on the gun | What plays | Fields to fill |
| --- | --- | --- |
| Exactly 1 | One random clip for each shot | `fireSounds`, at least one |
| 2 or more (only the first two play) | `fireStart`, then `fireSustained` looping on the second source, then `fireEnd` | all three |

- Choose by how the gun should sound, not by its rate of fire. Stock guns with one source fire up to
  750 rounds a minute, and guns with a loop fire as slowly as 550. Of the 86 stock guns, 32 have one
  source and 54 have two.
- A wrong count fails as the shot is fired, before the bullet exists (`Gun.cs:603`). No source or an
  empty `fireSounds` throws on the first shot. Two sources with no `fireSustained` throw once the
  gun fires twice in a row, which is what a single-shot cannon with a spare second source does.
- The sound code is skipped when the unit is more than about 1,000 m from the camera
  (`displayDetail` below 1). A gun set up wrong can work at a distance and break up close, so test
  it from beside the unit.
- The gun overwrites `volume` and `pitch` on its sources at start. Set them on the `Gun`.

## One loop in the game's mix before the set

1. Source exterior loops only from stationary recordings with stable pitch. Strip the Doppler sweep
   from any recording of a moving aircraft.
2. Make one representative loop and audition it in the game's own mix and gain: idle to full
   throttle, several repetitions, a moving camera.
3. Ask the user to listen and approve it. Automated audio checks are a floor; they never replace a
   person listening.
4. Only then produce the full set.

## Every clip

- Keep true peaks unclipped; never get loudness by clipping. Remove fixed tones.
- Record each file's source and licence ([release.md](release.md#public-docs)).
- Follow every clip through its prefab assignment to an in-game listen.

The section on gun sounds was suggested by GryphusOne's Unity guide for Nuclear Option.
