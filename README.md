# SurfPlay

An Android web browser with a built-in media player and download manager, written with .NET MAUI.

## Features
- Tabbed browsing, private tabs, bookmarks, history and address suggestions
- Ad and tracker blocking, site permission controls and a privacy dashboard
- Video and audio downloads, including HLS and DASH streams with a choice of resolution
- Media3 player with background audio and lock-screen controls
- Desktop site mode, data saver, light and dark themes

DRM-protected and live streams cannot be downloaded. Some sites may not work.
Download only content you have the right to save, and follow each site's terms.

## Requirements
- .NET 10 SDK with the MAUI Android workload
- Android SDK
- Android 10 (API 29) or newer on the device

## Build
Debug build (installs next to the release app, as `com.personal.surfplay.debug`):

    dotnet build SurfPlay.csproj -f net10.0-android

Signed release APK:

1. Create your own keystore with the key alias `surfplay`. Keep it outside the repository.
2. Set the environment variables `SURFPLAY_KEYSTORE_PATH` and `SURFPLAY_KS_PASS`.
3. Run `build-release.cmd` (Windows) or `build-release.sh`.

The in-app update check reads the releases of `shadow3538/SurfPlay`. Forks should change `Owner` and `Repo` in `UpdateChecker.cs`.
