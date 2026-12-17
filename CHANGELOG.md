# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Security
- Hardened `ADownloadGateway` and `LGDownloader` with HTTPS enforcement, path-traversal protection (`bin/` containment), atomic `.tmp` writes, and crash-safe exception handling.
- Hardened `GithubManager` with `: IDisposable`, 15s HTTP timeout, and GitHub host allowlist validation.
- Hardened `Cs2GsiService` with bounded concurrent client slots (`SemaphoreSlim`), true async I/O timeouts (`CancellationTokenSource`), and `ArrayPool<byte>` buffer reuse.

### Changed
- Modularized `MainWindow.xaml.cs` (1,269 lines) into cohesive partial files: `MainWindow.xaml.cs` (lifecycle & initialization), `MainWindow.Actions.cs` (menu, toggles, keybinds & UI effects), and `MainWindow.Configuration.cs` (config loading & sync).
- Converged default `Mouse Movement Method` from legacy `Mouse Event` to standard `SendInput` across `Dictionary.cs` and all preset configs.
- Reduced `RcsCoordinator` idle CPU wakeups (50ms when disabled, 20ms when no active weapon).
- Fixed final nullable annotation in `StreamGuardManager.FindParentWindow` call site.

## [1.1.0] - 2026-12-17

### Added
- Imported C# / WPF source code under `src/` (`Aimmy2.sln`, `Aimmy2.csproj`, `AILogic/`, `RCS/`, `InputLogic/`, `UISections/`).
- Added `.NET 8` Windows build verification job (`Build (.NET 8 Windows)`) to `.github/workflows/ci-gitflow.yml`.
- `CS2_HighFPS_256.cfg` and `CS2_Precision_640.cfg` presets for 256px and 640px models.
- JSON config & weapon pattern CSV validation in `.github/workflows/ci-gitflow.yml`.
- One-click installer/updater script (`scripts/install.ps1`) with SHA256 verification.

### Changed
- Modularized `AIManager.cs` (1,741 lines) into cohesive partial files: `AIManager.cs` (core loop & aiming), `AIManager.Models.cs` (ONNX model lifecycle & buffers), and `AIManager.Benchmark.cs` (profiling & benchmark runner).
- Eliminated all remaining C# compiler and nullable reference warnings across UI, Theme, StreamGuard, and utility classes (0 CS warnings).
- Aligned `System.Management` package to `8.0.0` for `net8.0-windows` and resolved core nullable/unused-variable compiler warnings (`AIManager`, `CaptureManager`, `MouseManager`, `ddxoftMouse`, `UI`, `MainWindow`, `SettingsMenuControl`).
- Upgraded `.github/workflows/release.yml` to automatically build and publish `Aimmy-CN-<tag>-win-x64.zip` alongside `Aimmy-CN-configs-<tag>.zip` and `SHA256SUMS.txt`.
- Aligned `CS2_SmoothLock.cfg` (`Sticky Aim Threshold: 85`) with `README.md` and added missing RCS fields.
- Cleaned float precision artifacts (`NMS IoU Threshold: 0.55`) and reset `bin/toggles.cfg` debug flags to `false`.

### Removed
- Removed duplicate `src/Aimmy2/Aimmy2.sln` (keeping `src/Aimmy2.sln`).
- Untracked machine-specific `bin/performance-helper.cfg` and added it to `.gitignore`.

## [1.0.0] - 2026-12-17

### Added
- Initial GitFlow repository structure (`main` and `develop` branches).
- `README.md` documentation, `bin/configs/` (`Default.cfg`, `CS2_SmoothLock.cfg`), and 17 weapon recoil patterns (`bin/patterns/*.csv`).
- Clean Windows x64 runtime package (`Aimmy-CN-v1.0.0-win-x64.zip`) and ONNX models package (`Aimmy-CN-models-v1.0.0.zip`) published via GitHub Releases, excluding `.pdb`, `win-arm64`, `browser`, and duplicate DLLs.
- GitFlow CI guard (`.github/workflows/ci-gitflow.yml`) and automated Release workflow (`.github/workflows/release.yml`).
- Release packaging script (`scripts/package-release.ps1`).
