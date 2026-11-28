# ArchLight

A lightweight Windows night-light utility with adjustable screen color temperature, brightness controls, automatic scheduling, and a customizable interface.

## Download ArchLight

Download the package for your Windows architecture from [Releases](https://github.com/archfirein/ArchLight/releases/latest).

| Windows architecture | Installer | Portable ZIP |
| --- | --- | --- |
| x64 — most Intel/AMD 64-bit PCs | `ArchLight-Installer.win-x64.exe` | `ArchLight.win-x64.zip` |
| x86 — 32-bit Windows | `ArchLight-Installer.win-x86.exe` | `ArchLight.win-x86.zip` |
| ARM64 — Windows on ARM | `ArchLight-Installer.win-arm64.exe` | `ArchLight.win-arm64.zip` |

Check **Settings > System > About > System type** if you are unsure which package to choose. x64 and x86 builds require .NET Framework 4 or later. The ARM64 build requires an ARM64-capable .NET Framework 4.8.1 installation on a compatible Windows version.

## Features

- Adjust color temperature from **1800 K to 6500 K**.
- Adjust screen brightness from **25% to 100%** using software controls.
- Apply the filter to the primary display or to every connected extended display with **Apply filter to all displays**. The settings card reports how many selected displays verified the filter.
- Toggle the filter with the night-mode button or **Ctrl+Alt+N**.
- Choose manual operation, custom hours, or sunrise/sunset scheduling based on your selected location.
- Choose from five saved interface themes: **Yellow, White, Red, Blue, and Black**.
- Use the interface in **English, Turkish, Spanish, French, Chinese, Japanese, or Korean**. Theme names follow the selected language.
- Use a compact custom header, rounded controls, and a system-tray icon.
- Retain preferences and location across restarts, with atomic settings writes and backup recovery.

Interface themes change the application's appearance; color temperature and brightness control the screen filter separately.

## Getting started

1. Download the installer or portable ZIP matching your Windows architecture.
2. Run the installer, or extract the entire portable ZIP and open `ArchLight.exe`.
3. Select your language and theme from the header.
4. Set your preferred color temperature and brightness.
5. Choose manual operation or configure your location/custom hours for scheduling.
6. Use **Ctrl+Alt+N** to quickly toggle the filter.

In ArchLight 0.5.6, select **Apply filter to all displays** in the settings card to include all connected extended displays. Leave it unchecked for the primary display only. ArchLight saves each supported display's existing gamma curve before changing it and restores that curve when the filter is disabled or the display is removed from the selected scope. Additional displays are picked up automatically when connected.

Use the application's **Exit** command to fully stop it before replacing its files. A portable package does not require installation, but preferences are still stored in your Windows user profile.

## Settings and existing installations

The application is named **ArchLight**. For compatibility with earlier ArcLight installations, settings remain at `%APPDATA%\ArcLight\ayarlar.cfg`, and the installer retains the legacy installation directory. Existing settings are preserved during an upgrade. Back up the configuration file before moving to another PC.

## About this publication

Version **0.5.6** adds verified per-display filtering, automatic detection of display changes, and separate profile restoration. Existing configurations continue to target the primary display until the new option is enabled.

## Verification and limitations

Release assets include `SHA256SUMS.txt`. Compare downloaded files with the listed SHA-256 checksums using PowerShell:

```powershell
Get-FileHash .\ArchLight-Installer.win-x64.exe -Algorithm SHA256
```

Package validation checks architecture headers and verifies that each installer contains the same application as its matching portable ZIP. Dropdown tests cover repeated selection and dismissal; integration checks cover all 35 language/theme combinations with isolated settings.

The multi-display tests use a simulated display driver. Physical multi-monitor arrangements and ARM64 hardware require separate validation. Mirrored displays can share a Windows output. A display driver can reject gamma updates, and HDR, fullscreen games or other color tools may override them. ArchLight reports the number of outputs whose requested filter could be verified.

## Build from source

Run `build-release.ps1` in Windows PowerShell. The script uses Roslyn 4.8.0, downloading it from NuGet if no compiler path is supplied, and builds all three architectures, both source archives, and SHA-256 checksums.

```powershell
.\build-release.ps1 -OutputDirectory .\release
```

To use an existing compiler, add `-Compiler C:\path\to\csc.exe`.

- `Program.cs`: application behavior, scheduling, and display filter logic.
- `DisplayGamma.cs`: monitor detection, gamma verification and per-display restoration.
- `ModernUI.cs`: themed controls and interface presentation.
- `Settings.cs`: configuration persistence and recovery.
- `Installer.cs`: Windows installer.
- `LogoArtwork.cs` and `GenerateIcon.cs`: application artwork and icon generation.

## Reporting problems

Open an [issue](https://github.com/archfirein/ArchLight/issues) with your Windows version, architecture, ArchLight version, steps to reproduce, and any error text. For display issues, mention HDR, fullscreen/windowed mode, and other active screen-color tools. Remove personal information from screenshots and logs before posting.
