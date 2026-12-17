namespace Other
{
    public static class Localization
    {
        private static readonly Dictionary<string, string> Translations = new(StringComparer.Ordinal)
        {
            // Section titles & toggles
            { "Aim Assist", "瞄准辅助" },
            { "Aim Config", "瞄准配置" },
            { "Predictions", "目标预测" },
            { "Auto Trigger", "自动扳机" },
            { "FOV Config", "FOV 范围配置" },
            { "ESP Config", "ESP 透视配置" },
            { "Model Settings", "模型设置" },
            { "Settings Menu", "常规设置" },
            { "Screen Settings", "屏幕与采集设置" },
            { "Theme Settings", "主题设置" },

            // Toggles
            { "Constant AI Tracking", "持续 AI 追踪" },
            { "Sticky Aim", "目标锁定 (Sticky Aim)" },
            { "Y Axis Percentage Adjustment", "Y 轴百分比偏移" },
            { "X Axis Percentage Adjustment", "X 轴百分比偏移" },
            { "EMA Smoothening", "EMA 平滑" },
            { "Cursor Check", "准星位置检测" },
            { "Spray Mode", "连发扫射模式" },
            { "FOV", "启用 FOV 范围" },
            { "Dynamic FOV", "动态 FOV" },
            { "Third Person Support", "第三人称视角支持" },
            { "Show Detected Player", "显示检测框" },
            { "Show AI Confidence", "显示 AI 置信度" },
            { "Show Tracers", "显示追踪射线" },
            { "Enable Model Switch Keybind", "启用模型切换快捷键" },
            { "Collect Data While Playing", "游戏时采集训练数据" },
            { "Auto Label Data", "自动标注采集数据" },
            { "Mouse Background Effect", "鼠标背景光效" },
            { "UI TopMost", "窗口置顶" },
            { "Debug Mode", "调试模式" },
            { "StreamGuard", "防录屏/推流保护" },

            // Keybinds
            { "Aim Keybind", "主瞄准快捷键" },
            { "Second Aim Keybind", "备用瞄准快捷键" },
            { "Dynamic FOV Keybind", "动态 FOV 快捷键" },
            { "Model Switch Keybind", "切换模型快捷键" },
            { "Emergency Stop Keybind", "紧急停止快捷键" },

            // Sliders
            { "Sticky Aim Threshold", "锁定匹配阈值" },
            { "Sticky Aim Grace", "锁定宽限时间" },
            { "Lock Strictness", "锁定严格度" },
            { "Lock Rescue Confidence", "锁定保留置信度" },
            { "Mouse Sensitivity (+/-)", "鼠标灵敏度 (+/-)" },
            { "Mouse Jitter", "鼠标抖动" },
            { "Y Offset (Up/Down)", "Y 轴偏移 (上下)" },
            { "Y Offset (%)", "Y 轴偏移 (%)" },
            { "X Offset (Left/Right)", "X 轴偏移 (左右)" },
            { "X Offset (%)", "X 轴偏移 (%)" },
            { "Kalman Lead Time", "卡尔曼预判时间" },
            { "WiseTheFox Lead Time", "WiseTheFox 预判时间" },
            { "Shalloe Lead Multiplier", "Shalloe 预判倍率" },
            { "Auto Trigger Delay", "自动扳机延迟" },
            { "FOV Size", "FOV 大小" },
            { "Dynamic FOV Size", "动态 FOV 大小" },
            { "AI Confidence Font Size", "置信度字体大小" },
            { "Corner Radius", "圆角半径" },
            { "Border Thickness", "边框粗细" },
            { "Opacity", "不透明度" },
            { "AI FPS Limit", "AI 帧率限制" },
            { "AI Minimum Confidence", "AI 最低置信度" },

            // Slider units
            { "Pixels", "像素" },
            { "ms", "毫秒" },
            { "Sensitivity", "灵敏度" },
            { "Jitter", "抖动" },
            { "Offset", "偏移" },
            { "Percent", "%" },
            { "Seconds", "秒" },
            { "Frames", "帧" },
            { "Amount", "强度" },
            { "Size", "大小" },
            { "Radius", "半径" },
            { "Thickness", "粗细" },
            { "FPS", "FPS" },
            { "% Confidence", "% 置信度" },

            // Dropdown titles
            { "Mouse Movement Method", "鼠标移动方式" },
            { "Movement Path", "鼠标移动轨迹" },
            { "Detection Area Type", "目标选择策略" },
            { "Aiming Boundaries Alignment", "瞄准点对齐位置" },
            { "Prediction Method", "预测算法" },
            { "FOV Style", "FOV 样式" },
            { "Tracer Position", "射线起点位置" },
            { "Image Size", "推理图像尺寸" },
            { "Target Class", "目标类别" },
            { "Screen Capture Method", "屏幕采集方式" },

            // Dropdown options
            { "Mouse Event", "Mouse Event (默认)" },
            { "SendInput", "SendInput" },
            { "LG HUB", "罗技 G HUB" },
            { "Razer Synapse (Require Razer Peripheral)", "雷蛇 Synapse (需雷蛇外设)" },
            { "ddxoft Virtual Input Driver", "ddxoft 虚拟输入驱动" },
            { "Cubic Bezier", "三次贝塞尔曲线" },
            { "Exponential", "指数曲线" },
            { "Linear", "线性" },
            { "Perlin Noise", "柏林噪声" },
            { "Closest to Center Screen", "距离屏幕中心最近" },
            { "Closest to Mouse", "距离鼠标指针最近" },
            { "Center", "中心" },
            { "Top", "顶部" },
            { "Middle", "中部" },
            { "Bottom", "底部" },
            { "Kalman Filter", "卡尔曼滤波 (Kalman)" },
            { "Shall0e's Prediction", "Shall0e 预测" },
            { "wisethef0x's EMA Prediction", "wisethef0x EMA 预测" },
            { "Circle", "圆形" },
            { "Rectangle", "矩形" },
            { "Best Confidence", "最高置信度" },
            { "DirectX", "DirectX (推荐)" },
            { "GDI+", "GDI+" },

            // Colors
            { "FOV Color", "FOV 范围颜色" },
            { "Detected Player Color", "检测框颜色" },
            { "ESP Color", "ESP 颜色" },
            { "Theme Color", "主题颜色" },

            // Buttons & File Locators
            { "Run Performance Helper", "运行性能调优助手" },
            { "Save Config", "保存当前配置" },
            { "Refresh Displays", "刷新显示器列表" },
            { "ddxoft DLL Location", "ddxoft DLL 路径" },

            // RCS Module
            { "RCS Control", "压枪控制 (RCS)" },
            { "RCS Parameters", "弹道与协同参数" },
            { "Follow RCS", "弹道跟随点 (Follow RCS)" },
            { "RCS Enabled", "启用压枪补偿" },
            { "RCS GSI Auto Detect", "GSI 自动识枪" },
            { "RCS Smart Synergy", "视觉瞄准智能协同" },
            { "RCS Weapon", "当前压枪武器" },
            { "RCS Toggle Keybind", "压枪开关快捷键" },
            { "RCS Auto Detect Keybind", "自动识枪快捷键" },
            { "Regenerate CS2 GSI Config", "重新生成 CS2 GSI 配置" },
            { "RCS Game Sensitivity", "游戏内灵敏度" },
            { "RCS Intensity", "压枪强度倍率" },
            { "RCS Synergy Strength", "协同偏置强度" },
            { "RCS Jitter Timing", "时间抖动 (ms)" },
            { "RCS Jitter Movement", "轨迹幅度抖动 (%)" },
            { "Follow RCS Dot Size", "跟随圆点大小" },
            { "Follow RCS Color", "跟随圆点颜色" },
            { "RCS Aim With Follow Dot", "以弹道点为瞄准基准" },
            { "RCS Crop Follow Dot", "裁剪视野跟随弹道点" },
            { "RCS Follow Dot Scale", "弹道点缩放校准" },
            { "Multiplier", "倍率" },
            { "Px", "像素" }
        };

        public static string T(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            return Translations.TryGetValue(text, out var translated) ? translated : text;
        }
    }
}
