using Aimmy2.Class;
using Aimmy2.RCS;
using Aimmy2.UILibrary;
using Class;
using Other;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using UILibrary;

namespace Aimmy2.Controls
{
    public partial class RcsMenuControl : UserControl
    {
        private UISections.ColorPicker? _colorPickerInstance;
        private MainWindow? _mainWindow;
        private bool _isInitialized;

        private readonly Dictionary<string, bool> _localMinimizeState = new()
        {
            { "RCS Control", false },
            { "RCS Parameters", false },
            { "Follow RCS", false }
        };

        public RcsMenuControl()
        {
            InitializeComponent();
        }

        public void Initialize(MainWindow mainWindow)
        {
            if (_isInitialized) return;
            _mainWindow = mainWindow;
            _isInitialized = true;

            LoadMinimizeStatesFromGlobal();
            LoadRcsControl();
            LoadFollowRcs();
            LoadRcsParameters();
            ApplyMinimizeStates();

            RcsCoordinator.Instance.StatusChanged += OnRcsStatusChanged;
            UpdateStatusDisplay(RcsCoordinator.Instance.GetStatusSnapshot());
        }

        private void OnRcsStatusChanged(RcsStatusSnapshot snapshot)
        {
            Dispatcher.BeginInvoke(() => UpdateStatusDisplay(snapshot));
        }

        private void UpdateStatusDisplay(RcsStatusSnapshot s)
        {
            string weaponText = string.IsNullOrEmpty(s.ActiveWeapon)
                ? "无 (等待持枪)"
                : (RcsWeaponCatalog.GetProfile(s.ActiveWeapon)?.DisplayName ?? s.ActiveWeapon);

            RcsStatusLine.Text = $"压枪状态: {(s.Enabled ? "已启用" : "未启用")}  |  武器: {weaponText}";

            string gsiText = !s.GsiListening
                ? "未监听 (端口 59873 被占用)"
                : (s.GsiConnected ? $"已连接 (弹匣: {s.AmmoClip})" : "监听中 (等待 CS2 数据)");
            GsiStatusLine.Text = $"GSI 状态: {gsiText}  |  识枪: {(s.AutoDetect ? "自动" : "手动")}";

            string synergyText = s.AimWithFollowDot
                ? (s.AiSynergyEngaged ? "蓝点基准瞄准中 (直接吸蓝点)" : "蓝点基准待命 (未锁人时" + (s.Enabled ? "独立压枪" : "不干预") + ")")
                : (!s.SmartSynergy
                    ? "独立输出模式 (始终直接压枪)"
                    : (s.AiSynergyEngaged ? "智能协同接管中 (动态偏置)" : "智能协同待命 (未锁人时独立压枪)"));
            SynergyStatusLine.Text = $"协同模式: {synergyText}";
        }

        private void LoadMinimizeStatesFromGlobal()
        {
            foreach (var key in _localMinimizeState.Keys.ToList())
            {
                if (Dictionary.minimizeState.TryGetValue(key, out var val))
                    _localMinimizeState[key] = Convert.ToBoolean(val);
            }
        }

        private void SaveMinimizeStatesToGlobal()
        {
            foreach (var kvp in _localMinimizeState)
                Dictionary.minimizeState[kvp.Key] = kvp.Value;
        }

        private void ApplyMinimizeStates()
        {
            ApplyPanelState("RCS Control", RcsControlPanel);
            ApplyPanelState("RCS Parameters", RcsParamsPanel);
            ApplyPanelState("Follow RCS", FollowRcsPanel);
        }

        private void ApplyPanelState(string stateName, StackPanel panel)
        {
            if (_localMinimizeState.TryGetValue(stateName, out bool isMinimized))
                SetPanelVisibility(panel, !isMinimized);
        }

        private static void SetPanelVisibility(StackPanel panel, bool isVisible)
        {
            foreach (UIElement child in panel.Children)
            {
                bool keep = child is ATitle || child is ASpacer || child is ARectangleBottom;
                child.Visibility = keep ? Visibility.Visible : (isVisible ? Visibility.Visible : Visibility.Collapsed);
            }
        }

        private void TogglePanel(string stateName, StackPanel panel)
        {
            if (!_localMinimizeState.ContainsKey(stateName)) return;
            _localMinimizeState[stateName] = !_localMinimizeState[stateName];
            SetPanelVisibility(panel, !_localMinimizeState[stateName]);
            SaveMinimizeStatesToGlobal();
        }

        private void LoadRcsControl()
        {
            var ui = _mainWindow!.uiManager;
            var builder = new SectionBuilder(this, RcsControlPanel);

            builder
                .AddTitle("RCS Control", true, t =>
                {
                    ui.AT_RcsControl = t;
                    t.Minimize.Click += (_, _) => TogglePanel("RCS Control", RcsControlPanel);
                })
                .AddToggle("RCS Enabled", t => ui.T_RcsEnabled = t,
                    tooltip: "开启或关闭弹道压枪补偿（左键开火时生效）。")
                .AddToggle("RCS GSI Auto Detect", t => ui.T_RcsGsiAutoDetect = t,
                    tooltip: "通过 CS2 GSI 自动识别当前手持武器（持刀/手枪/空弹匣时自动停用）。")
                .AddDropdown("RCS Weapon", d =>
                {
                    string saved = AimSettings.RcsWeapon;
                    d.DropdownBox.SelectedIndex = -1;
                    ui.D_RcsWeapon = d;
                    foreach (var w in RcsWeaponCatalog.AllWeapons)
                        AddWeaponItem(d, w.Name, w.DisplayName);
                    d.SelectOption(string.IsNullOrEmpty(saved) ? "ak47" : saved);
                }, tooltip: "未开启 GSI 自动识枪时使用的手动武器弹道。")
                .AddKeyChanger("RCS Toggle Keybind", k => ui.C_RcsToggleKeybind = k,
                    tooltip: "按下此快捷键快速开关压枪补偿（默认 Insert）。")
                .AddKeyChanger("RCS Auto Detect Keybind", k => ui.C_RcsAutoDetectKeybind = k,
                    tooltip: "按下此快捷键快速开关 GSI 自动识枪（默认 Home）。")
                .AddButton("Regenerate CS2 GSI Config", b =>
                {
                    b.Reader.Click += (_, _) =>
                    {
                        bool ok = RcsCoordinator.Instance.RegenerateGsiConfig();
                        LogManager.Log(
                            ok ? LogManager.LogLevel.Info : LogManager.LogLevel.Warning,
                            ok ? "已重新生成 CS2 GSI 配置文件（若 CS2 已打开请重启游戏生效）。" : "未能自动定位 CS2 cfg 目录，请确认 Steam 与 CS2 已安装。",
                            true,
                            4000);
                    };
                }, tooltip: "自动向 CS2 的 game/csgo/cfg 目录写入 gamestate_integration_rcs.cfg。")
                .AddSeparator();
        }

        private void LoadFollowRcs()
        {
            var ui = _mainWindow!.uiManager;
            var builder = new SectionBuilder(this, FollowRcsPanel);

            builder
                .AddTitle("Follow RCS", true, t =>
                {
                    ui.AT_FollowRcs = t;
                    t.Minimize.Click += (_, _) => TogglePanel("Follow RCS", FollowRcsPanel);
                })
                .AddToggle("Follow RCS", t => ui.T_FollowRcs = t,
                    tooltip: "在屏幕中心显示跟随弹道变化的实时指示圆点。")
                .AddToggle("RCS Aim With Follow Dot", t =>
                {
                    ui.T_RcsAimWithFollowDot = t;
                    t.Reader.Click += (_, _) => RcsCoordinator.Instance.NotifyStatusChanged();
                }, tooltip: "开启后 Aimmy 将直接以弹道跟随点（蓝点）作为有效准星去对齐敌人，瞄准与压枪合二为一。")
                .AddToggle("RCS Crop Follow Dot", t =>
                {
                    ui.T_RcsCropFollowDot = t;
                    t.Reader.Click += (_, _) => RcsCoordinator.Instance.NotifyStatusChanged();
                }, tooltip: "连射压枪时让 AI 截屏视野跟随蓝点移动，防止目标偏出检测框上方导致丢锁。")
                .AddSlider("RCS Follow Dot Scale", "Multiplier", 0.01, 0.05, 0.30, 2.00,
                    s => ui.S_RcsFollowDotScale = s,
                    tooltip: "同时缩放蓝点显示与瞄准基准：对着墙扫一梭子，微调此值让蓝点轨迹与墙上弹孔重合即校准完成。")
                .AddSlider("Follow RCS Dot Size", "Px", 1, 1, 2, 16, s =>
                {
                    ui.S_FollowRcsDotSize = s;
                    s.Slider.ValueChanged += (_, _) => _mainWindow.UpdateFollowRcsStyle();
                }, tooltip: "弹道跟随指示圆点的像素直径。")
                .AddColorChanger("Follow RCS Color", c =>
                {
                    ui.CC_FollowRcsColor = c;
                    c.Reader.Click += (_, _) =>
                    {
                        if (_colorPickerInstance != null && _colorPickerInstance.IsVisible)
                        {
                            _colorPickerInstance.Activate();
                            return;
                        }

                        Color initialColor = Colors.Blue;
                        if (c.ColorChangingBorder.Background is SolidColorBrush scb)
                            initialColor = scb.Color;

                        _colorPickerInstance = new UISections.ColorPicker(initialColor, "Follow RCS Color");
                        _colorPickerInstance.ColorChanged += color =>
                        {
                            c.ColorChangingBorder.Background = new SolidColorBrush(color);
                            Dictionary.colorState["Follow RCS Color"] = $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
                            _mainWindow.UpdateFollowRcsStyle();
                        };
                        _colorPickerInstance.Closed += (_, _) => _colorPickerInstance = null;
                        _colorPickerInstance.Show();
                    };
                })
                .AddSeparator();
        }

        private void LoadRcsParameters()
        {
            var ui = _mainWindow!.uiManager;
            var builder = new SectionBuilder(this, RcsParamsPanel);

            builder
                .AddTitle("RCS Parameters", true, t =>
                {
                    ui.AT_RcsParameters = t;
                    t.Minimize.Click += (_, _) => TogglePanel("RCS Parameters", RcsParamsPanel);
                })
                .AddSlider("RCS Game Sensitivity", "Sensitivity", 0.01, 0.05, 0.10, 8.00,
                    s => ui.S_RcsGameSensitivity = s,
                    tooltip: "必须与 CS2 游戏内 sensitivity 数值完全一致，否则压枪幅度会偏大或偏小。")
                .AddSlider("RCS Intensity", "Multiplier", 0.01, 0.05, 0.50, 1.50,
                    s => ui.S_RcsIntensity = s,
                    tooltip: "压枪幅度微调倍率（默认 1.00）。")
                .AddToggle("RCS Smart Synergy", t =>
                {
                    ui.T_RcsSmartSynergy = t;
                    t.Reader.Click += (_, _) => RcsCoordinator.Instance.NotifyStatusChanged();
                }, tooltip: "开启后：未锁人时独立压枪；Aimmy 正在追踪瞄准目标时转为动态瞄准偏置，避免双重压枪。")
                .AddSlider("RCS Synergy Strength", "Multiplier", 0.01, 0.05, 0.00, 1.50,
                    s => ui.S_RcsSynergyStrength = s,
                    tooltip: "智能协同接管时叠加到瞄准点上的压枪偏置比例（默认 0.55）。")
                .AddSlider("RCS Jitter Timing", "ms", 0.1, 0.5, 0.0, 10.0,
                    s => ui.S_RcsJitterTiming = s,
                    tooltip: "每发间隔的毫秒级高斯时间抖动（默认 1.0 ms）。")
                .AddSlider("RCS Jitter Movement", "Percent", 0.1, 0.5, 0.0, 15.0,
                    s => ui.S_RcsJitterMovement = s,
                    tooltip: "每次连射弹道幅度的百分比高斯随机变化（默认 1.0%）。")
                .AddSeparator();
        }

        private void AddWeaponItem(ADropdown dropdown, string weaponKey, string displayName)
        {
            var item = new ComboBoxItem
            {
                Content = displayName,
                Tag = weaponKey,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0)),
                FontFamily = _mainWindow!.TryFindResource("Atkinson Hyperlegible") as FontFamily
            };
            item.Selected += (_, _) =>
            {
                Dictionary.dropdownState["RCS Weapon"] = weaponKey;
                RcsCoordinator.Instance.NotifyStatusChanged();
            };
            dropdown.DropdownBox.Items.Add(item);
        }

        public void Dispose()
        {
            RcsCoordinator.Instance.StatusChanged -= OnRcsStatusChanged;
            SaveMinimizeStatesToGlobal();
        }

        private class SectionBuilder
        {
            private readonly RcsMenuControl _parent;
            private readonly StackPanel _panel;

            public SectionBuilder(RcsMenuControl parent, StackPanel panel)
            {
                _parent = parent;
                _panel = panel;
            }

            public SectionBuilder AddTitle(string title, bool canMinimize, Action<ATitle>? configure = null)
            {
                var ctrl = new ATitle(title, canMinimize);
                configure?.Invoke(ctrl);
                _panel.Children.Add(ctrl);
                return this;
            }

            public SectionBuilder AddToggle(string title, Action<AToggle>? configure = null, string? tooltip = null)
            {
                var ctrl = _parent.CreateToggle(title, tooltip);
                configure?.Invoke(ctrl);
                _panel.Children.Add(ctrl);
                return this;
            }

            public SectionBuilder AddKeyChanger(string title, Action<AKeyChanger>? configure = null, string? tooltip = null)
            {
                var key = Dictionary.bindingSettings[title];
                var ctrl = _parent.CreateKeyChanger(title, key, tooltip);
                configure?.Invoke(ctrl);
                _panel.Children.Add(ctrl);
                return this;
            }

            public SectionBuilder AddSlider(string title, string label, double frequency, double buttonSteps,
                double min, double max, Action<ASlider>? configure = null, string? tooltip = null)
            {
                var ctrl = _parent.CreateSlider(title, label, frequency, buttonSteps, min, max, tooltip);
                configure?.Invoke(ctrl);
                _panel.Children.Add(ctrl);
                return this;
            }

            public SectionBuilder AddDropdown(string title, Action<ADropdown>? configure = null, string? tooltip = null)
            {
                var ctrl = new ADropdown(title, title, tooltip);
                configure?.Invoke(ctrl);
                _panel.Children.Add(ctrl);
                return this;
            }

            public SectionBuilder AddColorChanger(string title, Action<AColorChanger>? configure = null)
            {
                var ctrl = _parent.CreateColorChanger(title);
                configure?.Invoke(ctrl);
                _panel.Children.Add(ctrl);
                return this;
            }

            public SectionBuilder AddButton(string title, Action<APButton>? configure = null, string? tooltip = null)
            {
                var ctrl = new APButton(title, tooltip);
                configure?.Invoke(ctrl);
                _panel.Children.Add(ctrl);
                return this;
            }

            public SectionBuilder AddSeparator()
            {
                _panel.Children.Add(new ARectangleBottom());
                _panel.Children.Add(new ASpacer());
                return this;
            }
        }

        private AToggle CreateToggle(string title, string? tooltip = null)
        {
            var toggle = new AToggle(title, tooltip);
            _mainWindow!.toggleInstances[title] = toggle;
            toggle.SetInitialState((bool)Dictionary.toggleState[title]);
            toggle.Reader.Click += (_, _) =>
            {
                Dictionary.toggleState[title] = !Dictionary.toggleState[title];
                _mainWindow.UpdateToggleUI(toggle, Dictionary.toggleState[title]);
                _mainWindow.Toggle_Action(title);
            };
            return toggle;
        }

        private AKeyChanger CreateKeyChanger(string title, string keybind, string? tooltip = null)
        {
            var keyChanger = new AKeyChanger(title, keybind, tooltip);
            keyChanger.Reader.Click += (_, _) =>
            {
                keyChanger.KeyNotifier.Content = "...";
                _mainWindow!.bindingManager.StartListeningForBinding(title);
                Action<string, string>? handler = null;
                handler = (bindingId, key) =>
                {
                    if (bindingId == title)
                    {
                        keyChanger.KeyNotifier.Content = KeybindNameManager.ConvertToRegularKey(key);
                        Dictionary.bindingSettings[bindingId] = key;
                        _mainWindow.bindingManager.OnBindingSet -= handler;
                    }
                };
                _mainWindow.bindingManager.OnBindingSet += handler;
            };
            return keyChanger;
        }

        private ASlider CreateSlider(string title, string label, double frequency, double buttonSteps,
            double min, double max, string? tooltip = null)
        {
            var slider = new ASlider(title, label, buttonSteps, tooltip)
            {
                Slider = { Minimum = min, Maximum = max, TickFrequency = frequency }
            };
            slider.Slider.Value = Dictionary.sliderSettings.TryGetValue(title, out var val) ? Convert.ToDouble(val) : min;
            slider.Slider.ValueChanged += (_, _) => Dictionary.sliderSettings[title] = slider.Slider.Value;
            return slider;
        }

        private AColorChanger CreateColorChanger(string title)
        {
            var ctrl = new AColorChanger(title);
            ctrl.ColorChangingBorder.Background = (Brush)new BrushConverter().ConvertFromString(Dictionary.colorState[title]);
            return ctrl;
        }
    }
}
