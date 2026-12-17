# 贡献与 GitFlow 协作规范

本仓库采用标准 **GitFlow** 工作流，并通过 GitHub Actions 与分支保护规则强制执行。

## 一、分支模型

### 1. 长期分支（受保护，禁止直接 `git push`）
- **`main`**：生产发布分支。仅接受来自 `release/*` 或 `hotfix/*` 的 Pull Request 合并；每次合并后必须打语义化版本 Tag（`vX.Y.Z`）。
- **`develop`**：日常开发集成分支。仅接受来自 `feature/*`、`bugfix/*`、`release/*`、`hotfix/*` 或 `chore/*` 的 Pull Request 合并。

### 2. 临时分支（合并后删除）
- **`feature/<name>`**：从 `develop` 切出，完成后通过 PR 合回 `develop`（如 `feature/rcs-tuning`）。
- **`bugfix/<name>`**：从 `develop` 切出，修复开发中的问题后合回 `develop`。
- **`release/vX.Y.Z`**：从 `develop` 切出，仅做版本号更新、`CHANGELOG.md` 整理与发布前测试；完成后分别 PR 合入 `main`（打 Tag）与 `develop`。
- **`hotfix/vX.Y.Z`**：从 `main` 切出，用于线上紧急修复；完成后分别 PR 合入 `main`（打 Tag）与 `develop`。

## 二、提交与 PR 规范（Conventional Commits）

PR 标题与提交信息需遵循格式：`<type>(<scope>): <subject>`

常用 `type`：
- `feat`: 新功能或新配置预设
- `fix`: 问题修复（弹道、配置、脚本等）
- `docs`: 文档更新
- `refactor`: 重构（无功能变化）
- `perf`: 性能优化
- `ci`: GitHub Actions / CI 配置变更
- `build`: 打包或构建脚本变更
- `chore`: 日常维护、版本发布准备

示例：`feat(config): add CS2_SmoothLock preset`、`fix(rcs): adjust ak47 recoil curve`

## 三、二进制与模型管理策略

- **禁止** 将 `.exe`、`.dll`、`.pdb`、`.onnx`、`.zip` 等大文件或二进制产物提交到 Git 分支（CI 会自动拦截）。
- 程序本体与 `.onnx` 模型统一通过 `scripts/package-release.ps1` 打包，并上传至 **GitHub Releases**。

## 四、版本发布流程（SemVer）

1. 从 `develop` 创建 `release/vX.Y.Z` 分支，更新 `CHANGELOG.md`。
2. 提交 PR 将 `release/vX.Y.Z` 合入 `main` 并合回 `develop`。
3. 在 `main` 最新提交上打 Tag 并推送：`git tag -a vX.Y.Z -m "Release vX.Y.Z"`，`git push origin vX.Y.Z`。
4. GitHub Actions（`release.yml`）将自动创建/更新 Release 并上传配置包；如需附带程序本体与模型包，使用 `scripts/package-release.ps1` 生成后上传至对应 Release。
