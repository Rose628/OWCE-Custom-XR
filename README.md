# OWCE Custom XR — AI-assisted community fork

This experimental fork is being developed with **OpenAI ChatGPT**, based on [OWCE Remixed](https://github.com/11moo11/OWCE_Remixed) and [OWCE](https://github.com/OnewheelCommunityEdition/OWCE_App). Original project by @beeradmoore; upstream contributor credits and GPL-3.0 license are retained. The fork is not endorsed by Future Motion.

Target: iOS builds, factory Custom Shaping, and local recorded ride history. Compatibility with XR 4209/4134 and iOS 26 requires physical testing. No firmware updates or changes to factory safety protections are intended. The [CPSC recall remedy](https://www.cpsc.gov/Recalls/2023/Future-Motion-Recalls-Onewheel-Self-Balancing-Electric-Skateboards-Due-to-Crash-Hazard-Four-Deaths-Reported) remains separate; an app cannot substitute for it.

## What this fork is designed for

OWCE Custom XR is an iPhone-first community fork built around the original Onewheel+ XR, specifically hardware **4209** and firmware **4134**. The goal is to provide a useful independent Bluetooth Low Energy dashboard, factory Custom Shaping controls, and locally stored ride history on modern iOS, without requiring a PC or jailbreak for the intended authorized signing/installation workflow. No board firmware changes are made by these additions.

### Features added and refined in this fork

- **iOS 26 build support:** .NET 10 MAUI device builds through GitHub Actions, packaged as an unsigned IPA for authorized re-signing (e.g., Signulous). Build success does not guarantee installation on every iPhone.
- **Factory Custom Shaping:** XR-focused shaping controls using the existing board interface, plus ride-mode selection and descriptive mode labels where supported by the board.
- **Ride analytics:** local trip history, distance, speed, battery usage, regeneration and recorded telemetry when the controller supplies the underlying samples. Missing samples are explicitly marked unavailable.
- **GPS recording and ride review:** opt-in iPhone location recording, route review, time-based replay and elevation data when supported by the recorded samples. Location permissions and accurate data are required.
- **Board nicknames:** locally saved display names; does not rename the actual Bluetooth peripheral.
- **Beta 5 live status:** charging, disconnected, rider/footpad indicators, Ready to Send🤙🏻, and experimental signed-RPM movement direction. The badge is informational and not a safety or readiness guarantee.
- **Charging ETA:** estimated time to reported 100% based on observed changes in charge percentage; no estimate until sufficient recent telemetry. It does not control charging or certify cell balancing.
- **Diagnostics:** experimental controller fault-code explanations, session fault history, available battery cell voltages and temperature/current readings, and shareable diagnostic snapshots.

### Beta 6 (v1.5, build 6) — in validation

- Simplified live status: **Sending it!** while movement is reported, **Ready for dismount** when stationary RPM and rider presence are reported, and **Ready to Send🤙🏻** when stationary with no rider detected. These labels are informational, not safety instructions.
- Removed unverified individual footpad indicators and direction labels; raw telemetry remains in diagnostics.
- Auto-connect to the last successfully connected iOS peripheral, with a switch to disable it. After manual disconnect the app does not immediately reconnect. Connect manually once after installing this version to establish the remembered board.
- **Sleeping 😴** card shows the last recorded battery and available telemetry locally, with sample timestamps, even when the board is not connected. Cached stats are not live.

### Current beta and installation

**Beta 5 (v1.4, build 5)** compiled and packaged successfully for iPhone on GitHub Actions. See [the Beta 5 build and artifact](https://github.com/Rose628/OWCE-Custom-XR/actions/runs/53020787050). Download the ZIP artifact, extract the unsigned IPA, and use an authorized signing service to sign and install it. Artifacts expire; a new workflow run can produce a new build.

This is experimental software, not an official Future Motion app. The new status decoder, signed direction, fault interpretations and charging ETA still require real-board validation on the target XR. GPS and ride analytics depend on the phone and board supplying valid data. Do not use the status badge or ETA to make riding or charging safety decisions. Factory warnings and the manufacturer's recall guidance still apply. SimpleStop has not been added for the original XR.

### Development and attribution

This fork was developed with AI assistance from **OpenAI ChatGPT**, with feature requirements and iPhone testing driven by the project owner. The original OWCE and OWCE Remixed authors, all upstream contributor credits, and GPL-3.0 licensing remain intact. Android and other board models are inherited from upstream and are not the primary validation target of this fork.

## Original upstream documentation

Onewheel Community Edition (OWCE) App
===========

A cross-platform app for use with the [Onewheel](https://onewheel.com/) V1, Plus, XR, Pint, Pint X and GT.

NOTE: GT support requires patching with [Rewheel](https://github.com/rewheel-app/rewheel).
The newer board firmware no longer sends through voltage, as Future Motion removed it. Those versions are:
- XR with firmware 4155 and higher
- Pint with firmware 5059 and higher
_ Pint X, all firmware
- GT, all firmware

NOTE: Onewheel Community Edition app is not endorsed by or affiliated with Future Motion in any way.

Written in C# with [.NET MAUI](https://dotnet.microsoft.com/apps/maui) (.NET 10)

Open Source Project by [@beeradmoore](http://www.twitter.com/beeradmoore) 

## Available (soon) for free on:
* Android and WearOS: Available on Google Play
* iPhone and Apple Watch: Available on App Store

## How to build and run this project.

The app is a single [.NET MAUI](https://learn.microsoft.com/dotnet/maui/) project (`OWCE/OWCE/OWCE.csproj`) targeting **.NET 10**. It replaces the old Xamarin.Forms solution (Xamarin reached end of support in May 2024).

### Prerequisites

1. The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`global.json` pins the major version).
2. The MAUI workload for the platform(s) you want to build:
   ```bash
   dotnet workload install maui-android   # Android - Windows, macOS or Linux
   dotnet workload install maui-ios       # iOS - macOS only
   ```
3. A JDK (17 or newer) and the Android SDK for Android builds. If you do not have the Android SDK yet, the .NET Android tooling can install it for you:
   ```bash
   dotnet build OWCE/OWCE/OWCE.csproj -f net10.0-android -t:InstallAndroidDependencies -p:AndroidSdkDirectory=$HOME/android-sdk -p:AcceptAndroidSDKLicenses=True
   ```
   (Then pass the same `-p:AndroidSdkDirectory=...` to the builds below, or set `ANDROID_HOME`.)
4. For iOS you also need Xcode (the version required by your .NET SDK) on a Mac.

### Build

```bash
# Android (builds an APK/AAB, works on any OS)
dotnet build OWCE/OWCE/OWCE.csproj -f net10.0-android

# iOS (macOS only)
dotnet build OWCE/OWCE/OWCE.csproj -f net10.0-ios
```

To deploy to a connected Android device/emulator use `dotnet build OWCE/OWCE/OWCE.csproj -f net10.0-android -t:Run`. In Visual Studio or Rider open `OWCE/OWCE.sln` and pick the target framework from the run dropdown. Only the Android target is built by default on Windows and Linux; iOS is added automatically on macOS (or on Windows with a paired Mac via `-p:BuildIos=true`).

NOTE: Because the app depends on the Onewheels low-energy Bluetooth, it will not function correctly in a simulator/emulator. For best results, deploy to a physical device. Debug builds running in a simulator/emulator use `MockOWBLE` to replay sample ride data.

### Project layout

* `OWCE/OWCE/` - the app. Shared code (pages, views, board logic) lives here, platform code lives under `Platforms/Android` and `Platforms/iOS`.
* `OWCE/OWCE/Platforms/*` - Bluetooth (`OWBLE`), permission prompts and Apple Watch bridge per platform. They are registered with dependency injection in `MauiProgram.cs`.
* `OWCE/OWCE.WatchOS/` - the Apple Watch app. This is still a legacy Xamarin.watchOS project: .NET MAUI does not support watchOS apps, so it is not part of `OWCE.sln` and can not be built with the .NET 10 SDK. See [Documentation/WatchApplication.md](Documentation/WatchApplication.md).

## Frequently (or not so frequently) Asked Questions

### Why did you create this?

There are quite a number of members on the [Onewheel Owners Facebook group](https://www.facebook.com/groups/onewheelownersgroup/) that, for one reason or another, don't like the stock app by Future Motion. I figured, why not create an app with its development shaped by features that the community wants?

### Do other third-party apps already exist?

Yes, but Future Motion's firmware lockdowns prohibit them from being used. Such as pOnewheel[https://github.com/ponewheel/android-ponewheel] (deprecated) for Android and Float Deck (obsolete) for iOS. However, the problem is that one is for Android, and the other is for iOS. Wouldn't it be better if there was just 1 app with the exact same feature sets shared across both platforms?

### Does this change how my Onewheel performs?

No. This app uses the same Bluetooth low energy (BLE) interface that the official Onewheel app uses to read and display various stats.

### What Onewheels are supported?

Currently, v1, Plus, XR, and Pint. Pint X and GT have not yet been thoroughly tested.

### Will using this app void my warranty?

Although things such as riding your board without a helmet can void your warranty, we don't believe that using third-party apps will void your warranty.
