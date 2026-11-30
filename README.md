# Ferrite Hosting

Ferrite Hosting is a Windows app that creates and runs Minecraft servers (Paper, Fabric, Forge, vanilla and more),
with add-ons, backups, port forwarding, playit.gg tunnels and a phone remote.

## What's where

- `src/` - the PC app (C#, .NET 8)
- `ui/` - the app's web interface (HTML, CSS, JavaScript)
- `mobile/` - the phone remote (Capacitor); the Android project is in `mobile/android`
- `assets/`, `tools/` - icons and the scripts that make them
- `build-all.cmd` - builds the phone app (`release\Ferrite Hosting.apk`) and the PC app (`Ferrite Hosting.exe`)

## Building

You need the .NET 8 SDK, Node.js and Android Studio (for its Android SDK and JDK). Then run `build-all.cmd`.

These private files are not in the repository. Add your own before building:

- `firebase-config.json` - your Firebase web config for the phone remote. Copy `firebase-config.example.json` and fill it in.
- `mobile/keystore/release.jks` and `mobile/keystore/keystore.properties` - the key that signs the Android app.
  `keystore.properties` has `storeFile`, `storePassword`, `keyAlias` and `keyPassword`.
