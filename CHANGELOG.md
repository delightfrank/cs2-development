# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-17

### Added
- Initial GitFlow repository structure (`main` and `develop` branches).
- `README.md` documentation, `bin/configs/` (`Default.cfg`, `CS2_SmoothLock.cfg`), and 17 weapon recoil patterns (`bin/patterns/*.csv`).
- Clean Windows x64 runtime package (`Aimmy-CN-v1.0.0-win-x64.zip`) and ONNX models package (`Aimmy-CN-models-v1.0.0.zip`) published via GitHub Releases, excluding `.pdb`, `win-arm64`, `browser`, and duplicate DLLs.
- GitFlow CI guard (`.github/workflows/ci-gitflow.yml`) and automated Release workflow (`.github/workflows/release.yml`).
- Release packaging script (`scripts/package-release.ps1`).
