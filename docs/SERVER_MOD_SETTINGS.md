# Server mod settings v1

Server administrators can configure trusted local JavaScript components from Servers > selected server > Mods > Configure. The installed component supplies a single-line JSON manifest near its top (first 32 lines). No server-specific C# code or additional client DLL is needed.

Example:

```js
// @orbus-server-mod {"schemaVersion":1,"id":"ExampleMod","name":"Example Mod","description":"Example server settings.","settingsFile":"ExampleMod.settings.json","adminSettings":[{"id":"enabled","label":"Enabled","description":"Enable this feature.","type":"boolean","default":false,"requiresRestart":false}]}
```

Supported types: boolean, integer, number, enum. Numeric controls specify min/max, enum controls specify options (array of strings). Each setting supplies a typed default and can specify requiresRestart. The settings file must be exactly <id>.settings.json next to the installed component. It contains a JSON object keyed by setting IDs. RM validates values and preserves additional keys when saving. It writes using a temporary sibling file and replacement. A component must implement its own settings consumption; RM does not execute JS or guarantee a live server has accepted the new values. Components may read the file on startup or live, as documented by the mod.

This local administrator interface intentionally has no remote endpoint. Player-facing ModCore discovery and choices require a separate authenticated transport bound to the connected server and character. Do not expose admin settings to players or use client-provided player IDs as authentication. Only install trusted server components. Disable/enable/install still require the existing game restart.

First consumer: OrbusAbilities, with two experimental admin settings, triplicity and upgrade, disabled by default.
