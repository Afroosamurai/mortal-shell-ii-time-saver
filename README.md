# Mortal Shell II — Offline Time Saver

![Leap of Logic Time Saver banner](assets/banner.png)

An independent, offline-only trainer for players who want control over repetition, travel time, resources, and experimentation in their own single-player game.

Created by **Leap of Logic / AfroSamurai**.

This project is unofficial and is not affiliated with, endorsed by, or supported by Cold Symmetry or the game's publisher. Mortal Shell and related names are trademarks of their respective owners.

## Supported build

- Platform: Windows x64
- Game executable: `MortalShell2-Win64-Shipping.exe`
- Build: `++Sparta-Depot+Day1+CL92086-CL-0`
- Required game SHA-256: `BDEDDB33D61E876E94B6C30C8EA198AECFDEFFB557D6F5678C92D1C4C17AAE69`

The trainer fails closed on other executable builds. A game update may require a trainer update.

## Features

- God Mode
- Infinite abilities
- Infinite healing charges
- Gold and Gloom reward multipliers
- Critical-hit chance control
- Exact Gloom, Gold, and Glimpses amounts
- Movement-speed control
- Shell Points
- Add carried Ova while leaving deposited progression untouched
- Weapon and sidearm level increases
- Healing capacity and efficiency upgrades
- Set all currently equipped Tarstones to displayed level 1–3
- Exact Tarcores, Ventrium, Laterite, Dorsalite, Thoracium, and Thoracium Prime amounts
- Selective map reveals for beacons, dungeons, Corrupted Trial Statues, fragments, gates, hub, traversal, Shell objectives, sidearm objectives, and weapon objectives
- Confirmed full-map reveal

## Installation and use

1. Back up your save files.
2. Start Mortal Shell II and load into the game world.
3. Run `MortalShell2-TimeSaver.exe` and approve the Windows administrator prompt.
4. Wait for the trainer to show that the supported Day 1 build was detected.
5. Enable only the options you want.

Queued inventory and progression actions run on the game's own thread. If the trainer says an action is queued, move your character briefly and then reopen the relevant menu.

## Important warnings

- Use only in offline single-player play.
- Do not use with multiplayer, online services, or anti-cheat software.
- Back up saves before changing progression, materials, Tarstones, or map state.
- Map-reveal actions may persist and can expose exploration spoilers.
- Ova controls add carried Ova only. Deposit it through the normal hub interaction.
- Re-equip Tarstones once if an already-open menu has cached an old level effect.
- The trainer intentionally refuses to attach when known anti-cheat modules are loaded.

## Save backup

The default Windows save directory is:

`%LOCALAPPDATA%\MortalShell2\Saved\SaveGames`

Copy that folder somewhere safe while the game is closed.

## Security and privacy

This trainer modifies the supported game's memory while it is running. Administrator access is required because the game process is elevated on the supported setup.

The trainer contains no advertising, installer, updater, telemetry, account system, network client, or bundled game files. Its exact release checksum is included in `CHECKSUMS.txt`.

Some antivirus products treat unsigned process-memory tools as suspicious. Verify the checksum and obtain releases only from the original project page.

## Support

When reporting a problem, include:

- Store and game version
- Game executable SHA-256
- Trainer version
- Which option failed
- Whether the option worked before the latest game update

Never upload copyrighted game executables, DLLs, saves, or symbols in a public report.
