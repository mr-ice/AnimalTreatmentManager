# Windows installer (Windows 10 / 11)

This folder contains an [Inno Setup](https://jrsoftware.org/isinfo.php) script that produces a single `Setup.exe` with a normal **Uninstall** entry in **Settings → Apps**.

## What end users need

- Windows 10 or 11 (64-bit).  
- **No .NET SDK** is required if you ship a **self-contained** build (the script below does that).

## One-time setup (on a build machine)

1. Install [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Install [Inno Setup 6](https://jrsoftware.org/isdl.php) (default path is fine).

## Build the installer

### Option A — PowerShell script (recommended)

From the **repository root**:

```powershell
.\installer\build-installer.ps1
```

This will:

1. `dotnet publish` a **self-contained** `win-x64` app to  
   `src\AnimalTreatmentManager\bin\Release\net10.0-windows\win-x64\publish`
2. Run `ISCC.exe` on `AnimalTreatmentManager.iss` if Inno Setup is installed.

The installer appears next to the script as:

`AnimalTreatmentManager-Setup-1.1.0.exe` (version matches `#define MyAppVersion` in the `.iss` file).

### Option B — Manual steps

1. Publish:

   ```powershell
   dotnet publish src\AnimalTreatmentManager\AnimalTreatmentManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o src\AnimalTreatmentManager\bin\Release\net10.0-windows\win-x64\publish
   ```

2. Open `installer\AnimalTreatmentManager.iss` in **Inno Setup** and choose **Build → Compile**,  
   or run:

   ```powershell
   & "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" installer\AnimalTreatmentManager.iss
   ```

## Uninstall

Users uninstall via **Windows Settings → Apps → Animal Treatment Manager → Uninstall**, or **Start menu → Animal Treatment Manager → Uninstall**.

## Version bumps

Edit `#define MyAppVersion` in `AnimalTreatmentManager.iss` before compiling.

## User data (not removed on uninstall)

Preferences, logs, and `treatment-conditions.json` live under:

`%AppData%\TexasHumaneHeroes\AnimalTreatmentManager\`

That folder is intentionally **not** deleted by the installer uninstall (so upgrades and reinstalls keep settings). Remove it manually if a full reset is needed.
