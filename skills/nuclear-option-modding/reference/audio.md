# Audio

Covers engine and effect sounds for aircraft and equipment. Read it before you source, make or
replace any sound.

## Start from the stock sounds

- Inventory the donor's sounds and the stock hooks before making any. Stock engines use an
  RPM-pitched loop plus a per-engine roar, low-passed in the cockpit.
- Stock hooks cover gear, tyres, speed brake, canopy jettison, scrape and flares. There is none for
  flaps, slats, doors, nozzles or opening the canopy: a sound there needs a mod hook.
- Unity clamps `AudioSource.volume` at 1. To make a sound louder than that, add a second source on a
  child object.
- A gear clip must outlast the slowest gear leg's travel.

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
