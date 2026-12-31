# Skye's Satchel 2.2

Offline item giver for the Steam legacy build of ELDEN RING 1.04 / 1.04.1.
Search 2,673 items and add them to your inventory. Offline, EAC off.

BETA: checked against two public tools that gave items on 1.04, but not yet run
in the real game. Back up saves first.

## Works with these loaders

- Mod Engine 3: any Elden Ring `.me3` profile, including Crowd Control's
- Mod Engine 2: any `.toml` with an `external_dlls` list
- Elden Mod Loader: pick `mod_loader_config.ini`

## Use

1. Extract the whole folder. Keep the `.exe` and `.dll` together.
2. Run `SkyesSatchel.exe`.
3. Under **Mod setup**, pick the setup you START THE GAME WITH. Use **Browse...** if it is not listed.
4. Press **Back up saves**, then **Install**.
5. Start the game the way you normally do and load a character.
6. Pick an item, then press **Give to inventory**. Try one cheap item first.
   Double-clicking an item also gives it.

For one-of-a-kind items (key items, spells, Memory Stones), keep quantity at 1.

## Crowd Control + Item and Enemy Randomizer

- Run the randomizer first. Install Skye's Satchel last.
- Pick the `.me3` profile that your randomized launch uses.
- If Crowd Control or the randomizer rewrites its profile, press Install again.
- Using the randomizer's own launcher instead: add `skyes_satchel.dll` with
  its "All dll mod" button, then pick `config_eldenringrandomizer.toml` here.
- Do not press Give in the same moment a Crowd Control effect fires.

## Steam legacy

**Game found** shows which `eldenring.exe` was detected. If your 1.04 copy is in
another folder, that line may show your normal Steam copy instead. A Steam
update or "verify files" can replace a legacy build.
Mod Engine 3 starts the game from your Steam library. For a 1.04 copy kept
elsewhere, start it with:

```
me3 launch --skip-steam-init --exe "<legacy-folder>\Game\eldenring.exe" -p "profile.me3"
```

## Other mods

Skye's Satchel does not replace game files or hook game functions, so it should
sit beside most mods. Expect trouble with:

- other item givers used at the same time
- mods that change what item IDs mean (you may get a different item)

## Problems

- **Load a character first**: you are at the title screen or on a loading screen.
- **No answer**: wrong setup picked, or the game was not restarted.
- **Refused: this game build is not a supported 1.04**: the DLL checks the game
  version itself. It did nothing.
- Details are in `SkyesSatchel\log.txt`, next to the installed DLL.

## Uninstall

Close the game, then press **Uninstall**. Your first original config stays next to the config as
`.skye-bak`. The remembered setup is in `%APPDATA%\SkyesSatchel`. Both can be
deleted.

## Migrating from the previous release

If this setup still loads the earlier DLL or config entry, press **Install**.
Skye's Satchel writes `skyes_satchel.dll`, updates the loader config, and removes
the earlier DLL and config entry so the game does not load both. Restart the
game after that. The remembered setup is read from the earlier AppData folder
when the new one is empty.

## Safety

No internet access, no admin rights. Full source for the app and the DLL is in
the `source` folder. Do not turn off antivirus. If it names a specific threat,
stop and check first. Do not take a save with spawned items onto the official
servers.

## Testing it (about 5 minutes)

1. Back up saves and use a spare character.
2. At the title screen press Give. It should say "load a character first".
3. In the world, give 1 Rune Arc, then a Dagger +3, then 5 Mushrooms.
4. Save, quit to title and load again. The items should still be there.
5. Send `log.txt` with the result, even if it worked.

## Build

On Windows, from `source`:

```
build.bat
```

That writes `SkyesSatchel.exe` and `skyes_satchel.dll` in the repository root.
The app builds with the .NET Framework C# compiler. The DLL needs MinGW-w64
(`gcc` and `windres`).

GitHub Actions builds the same unsigned binaries on `windows-latest`. Release
binaries must be re-signed before distribution; see [SIGNING.md](SIGNING.md).
Machine-specific signing values belong in gitignored `signing.local.json` or
environment variables. Copy `signing.local.json.example` for the placeholder
shape.

## Credits

- The Grand Archives 1.04 item list: item IDs and names, code patterns and
  call layout.
- eldenring-practice-tool by veeenu: 1.04 addresses, code patterns and the
  character check.
- elden-ring-weapon-calculator by Tom Clark (MIT): weapon upgrade limits.
- ERItemGiver: the idea of a searchable item giver. No files from it are used.

Not affiliated with FromSoftware, Bandai Namco or Crowd Control. Use at your
own risk.

## License

Copyright (c) 2026 Aporia Nous.

This project is licensed under the MIT License. See [LICENSE](LICENSE).
