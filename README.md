# Stuck Patients Fix

A Cities: Skylines II code mod that fixes a base-game bug: cims who get stuck in hospitals forever, die there and are never collected.

- **Paradox Mods:** https://mods.paradoxplaza.com/mods/164478/Windows
- **Forum thread:** https://forum.paradoxplaza.com/forum/threads/stuck-patients-fix-cims-stuck-in-hospitals-dead-never-collected-homes-blocked.1946775/
- **Bug report:** https://forum.paradoxplaza.com/forum/threads/deceased-cims-do-not-get-an-order-to-pick-up-several-thousands-alone-deceased-people-living-in-the-city-for-years.1936462/

To play with it, subscribe on Paradox Mods. This repository is the source code.

![Stuck Patients Fix](StuckPatients/Properties/Thumbnail.png)

## The bug

A cim recovers before leaving for the hospital, but the trip isn't cancelled. They get admitted while healthy, and the hospital drops them from its patient list but never clears their "In hospital" status, so they never leave. When they eventually die, no hearse is sent and the hospital doesn't process them. Their homes stay blocked by dead residents.

## What the mod does

- **Prevent stuck patients** (on by default): releases healthy cims the hospital already discharged but who never left.
- **Auto-remove stuck dead** (on by default): every ~3 in-game hours, or with a button, removes dead cims the hospital will never process, the same way the game deletes its own dead patients.
- **Scan hospitals**: shows how bad it is in your city; the full report goes to the `StuckPatients` log.
- Save a backup before the first cleanup.
- **Game version lock**: the fixes only run on game versions they have been checked against. On a new patch they switch off (scanning still works) until the mod is updated.
- Nothing is stored in the save; safe to remove at any time.

## Under the hood

Everything is in `StuckPatientSystem.cs`; the code lives in the `StuckPatients` project. In vanilla, `HospitalAISystem` drops patients without a `HealthProblem` from its list but leaves `TravelPurpose` at `InHospital`, and `CitizenBehaviorSystem` skips anyone who has a `TravelPurpose`. The mod doesn't replace or patch any game system.

## Building

1. Install the Cities: Skylines II modding toolchain from the game (Options › Modding).
2. Open `StuckPatients.slnx` in Visual Studio 2022 (17.13 or newer) or later.
3. Build. The toolchain copies the build into the game's local `Mods` folder.

## Credits

Thanks to yoshimitsu.k.i.a for the analysis in the [bug report](https://forum.paradoxplaza.com/forum/threads/deceased-cims-do-not-get-an-order-to-pick-up-several-thousands-alone-deceased-people-living-in-the-city-for-years.1936462/).

## License

MIT, see [LICENSE](LICENSE). Feel free to learn from it or reuse it.

This mod was created with the assistance of AI.
