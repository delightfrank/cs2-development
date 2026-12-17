# Aimmy-CN (CS2 视觉追踪 + 原生弹道压枪整合版)

> **⚠️ 免责声明 / Disclaimer**  
> 本仓库内容仅供 **计算机视觉（DirectML 目标检测）、多目标追踪（Kalman + Sticky Aim）及人机交互闭环控制** 的离线技术研究与学习。  
> 请仅在 **离线人机 / 本地 `-insecure` 练枪图** 中测试，**严禁用于 VAC 或第三方反作弊平台保护的联机对局**，违规使用导致的一切后果由使用者自行承担。

> **📦 获取完整运行包与模型**  
> 本 Git 仓库仅追踪配置文件、弹道数据、文档与自动化工作流（不含 `.exe` / `.dll` / `.onnx` 二进制文件）。  
> 请前往 **[GitHub Releases](https://github.com/delightfrank/cs2-development/releases)** 下载对应版本的 `Aimmy-CN-vX.Y.Z-win-x64.zip` 与 `Aimmy-CN-models-vX.Y.Z.zip` 并解压到同一目录即可使用。  
> 仓库协作与发布遵循 GitFlow 规范，详见 [CONTRIBUTING.md](CONTRIBUTING.md)。

---

## 一、项目简介

本项目基于开源 AI 视觉辅助框架 **Aimmy V2**（.NET 8 WPF + ONNX Runtime DirectML）进行中文适配与深度整合，并在 C# 端原生移植了 **Artanis-RCS** 的核心能力，将「视觉目标追踪」与「武器弹道补偿」统一为单闭环系统。

### 核心特性
- **DirectML 零拷贝 GPU 推理**：通过 DXGI Desktop Duplication + D3D12 Compute Shader 直接将屏幕裁剪送入显存推理，支持多种输入分辨率（`256×256` / `416×416` / `640×640`）。
- **Sticky Aim 防丢锁追踪**：内置多目标线性分配 + 卡尔曼滤波状态预测（支持平滑移动路径、目标速度预测、动态 FOV 与低置信度 Rescue 续锁）。
- **原生 17 武器压枪系统（RCS）**：
  - 集成 CS2 17 把主流自动武器弹道（AK-47、M4A4、M4A1-S、Galil、FAMAS、SG 553、AUG、P90、PP-Bizon、UMP-45、MAC-10、MP5-SD、MP7、MP9、M249、Negev、CZ75-Auto）；
  - 复用 Aimmy 5 种鼠标输出后端（`Mouse Event` / `SendInput` / `LG HUB` / `Razer` / `ddxoft`）；
  - 修复原版 `Artanis-RCS` 毫秒级时间抖动单位错乱的问题。
- **CS2 GSI 自动识枪**：本地 `127.0.0.1:59873` 监听 CS2 Game State Integration，自动生成 `gamestate_integration_rcs.cfg`，实时识别存活状态、当前持枪与弹匣余弹（持刀/手枪/空弹匣自动停用）。
- **弹道跟随点（Follow RCS 蓝点）统一瞄准基准**：
  - 置顶透明防点击浮层实时渲染当前连射弹道偏移点（蓝点）；
  - 开启 **「以弹道点为瞄准基准」** 后，Aimmy 直接以蓝点作为有效准星对齐目标，锁人开火时后台自动暂停独立鼠标输出，避免双重压枪；
  - 开启 **「裁剪视野跟随弹道点」** 后，连射下压时 AI 截屏视野会跟随蓝点同步移动，防止目标偏出检测框上沿；
  - `Auto Trigger` 的准星框内判定在连射时自动切换为判定蓝点是否落在目标框内。

---

## 二、目录结构

```text
Aimmy-CN/
├── YmmiaV2.exe                     # 主程序入口（.NET 8 Windows x64）
├── YmmiaV2.dll / .deps.json        # 主程序集与运行时配置
├── DirectML.dll / onnxruntime.dll  # DirectML 与 ONNX Runtime 原生推理库
├── bin/
│   ├── configs/
│   │   ├── Default.cfg             # 默认参数配置
│   │   ├── CS2_SmoothLock.cfg      # 适配 416 模型与防丢锁优化的配置预设
│   │   ├── CS2_HighFPS_256.cfg     # 适配 256 模型的高帧率低占用预设
│   │   └── CS2_Precision_640.cfg   # 适配 640 模型的远距离高精度预设
│   ├── models/                     # ONNX 目标检测模型目录
│   ├── patterns/                   # 17 把武器弹道 CSV 数据
│   ├── binding.cfg                 # 快捷键配置
│   ├── dropdown.cfg                # 下拉框选项状态
│   ├── toggles.cfg                 # 功能开关状态
│   └── colors.cfg                  # 浮层与主题颜色配置
└── runtimes/                       # 各平台原生依赖
```

---

## 三、内置兼容模型说明（`bin/models/`）

| 模型文件 | 真实输入尺寸 | 输出维度 | 类别 | 适用场景 |
|---|---|---|---|---|
| `cs2_v8_256.onnx` | `256×256` | `1×6×1344` | 2 类 (`CT`, `T`) | 极高帧率、低显卡占用 |
| `cs2_v11s_256.onnx` | `256×256` | `1×8×1344` | 4 类 (`警头`, `警头身`, `匪头`, `匪头身`) | 高帧率、区分头/身 |
| `cs2_v11s_320.onnx` | `320×320` | `1×6×2100` | 2 类 | 均衡视野与速度 |
| `cs2_v11s_416.onnx` | `416×416` | `1×8×3549` | 4 类 (`警头`, `警头身`, `匪头`, `匪头身`) | **推荐**：大视野 + 高帧率，适合配合 `CS2_SmoothLock.cfg` |
| `cs2_v11s_640.onnx` | `640×640` | `1×8×8400` | 4 类 (`警头`, `警头身`, `匪头`, `匪头身`) | 远距离高精度（GPU 占用较高） |
| `cs2_v8_640.onnx` | `640×640` | `1×6×8400` | 2 类 (`CT`, `T`) | 远距离全身检测 |
| `cs2_v8_320.onnx` | **`640×640`** | `1×8×8400` | 4 类 (`ct_body`, `ct_head`, `t_body`, `t_head`) | 注意：文件名写 320 但实际输入为 `640×640` |
| `CS2.onnx` / `CS2 by Kwnema.onnx` / `Counter-Strike 2 (Upperbody) by TDKadnan.onnx` | `640×640` | `1×5×8400` | 单类 (`Enemy`) | 死斗/混战不区分阵营 |
| `Universal_Hamsta_v5_Enhanced.onnx` | 动态尺寸 | 动态 | 单类 (`Enemy`) | 支持动态切换 `Image Size` |

> **提示**：4 类模型若在设置页保留 `Best Confidence`，不同部位切换可能导致 Sticky 断锁；建议在 **设置 → 模型设置 → 目标类别** 中固定单个目标类别（如 `匪头`、`匪头身` 等）。

---

## 四、快速上手

### 1. 运行环境与一键安装
- Windows 10 / 11 (x64)
- [.NET 8.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0)
- CS2 画面模式设为 **全屏窗口化（Fullscreen Windowed）**，建议以 **管理员身份** 运行 `YmmiaV2.exe`。
- 可使用仓库自带脚本一键下载并校验最新版程序与模型包：
  ```powershell
  .\scripts\install.ps1 -Version latest -InstallDir .\Aimmy-CN
  ```

### 2. 加载推荐配置
1. 启动 `YmmiaV2.exe`，点击左侧第 2 个图标（模型/配置页）；
2. 上方模型选择 **`cs2_v11s_416.onnx`**；
3. 下方配置选择 **`CS2_SmoothLock.cfg`**（已预调 `FOV=280`、`锁定严格度=2.6`、`匹配阈值=85px`、`宽限=220ms`）；
4. 如需区分敌我或仅锁头，前往第 3 个图标（设置页）修改 **`目标类别`**。

### 3. 压枪与蓝点校准（左侧第 4 个图标「压枪 (RCS)」）
1. 将 **`游戏内灵敏度`** 设为与 CS2 游戏内 `sensitivity` 完全一致；
2. 打开 **`弹道跟随点 (Follow RCS)`**（`以弹道点为瞄准基准` 与 `裁剪视野跟随弹道点` 默认已开启）；
3. 打开 **`GSI 自动识枪`**（首次启动已自动写入 CS2 cfg，若 CS2 在启动前已开着需重启一次游戏）；
4. 进练枪图对着墙扫一梭子，微调 **`弹道点缩放校准`**，使蓝点轨迹与墙上弹孔基本重合即可。

### 4. 自动扳机（Auto Trigger）使用条件
源码中「自动扳机」与「持续 AI 追踪」互斥，必须**同时满足**以下 3 条才会触发：
1. **关闭**「持续 AI 追踪（Constant AI Tracking）」；
2. **开启**「自动扳机（Auto Trigger）」；
3. 游戏中**按住主瞄准键（默认鼠标右键）或备用瞄准键（默认左 Alt）**，且 FOV 内命中目标。

---

## 五、默认快捷键

| 快捷键 | 功能 | 说明 |
|---|---|---|
| `鼠标右键` | 主瞄准快捷键 | 按住激活瞄准 / 自动扳机 |
| `左 Alt (LMenu)` | 备用瞄准快捷键 | 备选激活键 |
| `Insert` | 压枪开关快捷键 | 快速开关 `启用压枪补偿` |
| `Home` | 自动识枪快捷键 | 快速开关 `GSI 自动识枪` |
| `Delete` | 紧急停止快捷键 | 立即关闭所有 AI 瞄准、自动扳机与压枪功能 |
| `\` (`OemPipe`) | 切换模型快捷键 | 在可用模型间循环切换 |

---

## 六、游戏内提帧建议

1. 在 CS2 控制台适当限制游戏帧率（例如 `fps_max 160` ~ `180`），避免游戏把显卡队列完全吃满，给 DirectML 留出 15–20% 的 GPU 余量。
2. 优先选用真 `256×256` 或 `416×416` 模型（实测 RTX 5060 Laptop 下 `256` 模型推理耗时约 `1.2 ms`，`416` 模型约 `2–4 ms`）。
3. 将 CS2 分辨率适当下调（如 `1920×1080` 或 `1280×960`）可进一步减小相对视野裁剪误差并提升跟枪响应。

---

## 七、致谢

- 视觉检测与追踪框架：[Aimmy V2](https://github.com/Babyhamsta/Aimmy)
- CS2 弹道数据与压枪算法参考：[Artanis-RCS](https://github.com/ArtanisInc/Artanis-RCS)
