using Aimmy2.AILogic;
using Aimmy2.Class;
using Aimmy2.Controls;
using Aimmy2.MouseMovementLibraries.GHubSupport;
using Aimmy2.Other;
using Aimmy2.RCS;
using Aimmy2.Theme;
using Aimmy2.UILibrary;
using AimmyWPF.Class;
using Class;
using InputLogic;
using Other;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using UILibrary;
using Visuality;

namespace Aimmy2
{
    public partial class MainWindow : Window
    {
        #region Menu Management

        private UserControl GetOrCreateMenuControl(string menuName)
        {
            if (_menuControls[menuName] is { } cached) return cached;

            var control = CreateMenuControl(menuName);
            switch (control)
            {
                case AimMenuControl aim:
                    aim.Initialize(this);
                    LoadDropdownStates();
                    break;
                case SettingsMenuControl settings:
                    settings.Initialize(this);
                    LoadDropdownStates();
                    SettingsMenuControlInstance = settings;
                    break;
                case RcsMenuControl rcs:
                    rcs.Initialize(this);
                    break;
                case AboutMenuControl about:
                    about.Initialize(this);
                    UpdateAboutSpecs(about);
                    break;
                case ModelMenuControl models:
                    models.Initialize(this);
                    break;
            }

            _menuControls[menuName] = control;
            return control;
        }

        private UserControl CreateMenuControl(string menuName) => menuName switch
        {
            "AimMenu" => new AimMenuControl(),
            "ModelMenu" => new ModelMenuControl(),
            "SettingsMenu" => new SettingsMenuControl(),
            "RcsMenu" => new RcsMenuControl(),
            "AboutMenu" => new AboutMenuControl(),
            _ => throw new ArgumentException($"Unknown menu: {menuName}")
        };

        private void LoadMenu(string menuName)
        {
            var control = GetOrCreateMenuControl(menuName);
            if (control.Parent == null) ContentArea.Children.Add(control);
            if (_menuControls.TryGetValue(_currentMenu, out var previous) && previous != control && previous != null)
                previous.Visibility = Visibility.Collapsed;
            control.Visibility = Visibility.Visible;
            _currentMenu = menuName;
        }

        private void MenuSwitch(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string menu } button ||
                menu == _currentMenu || !_menuControls.ContainsKey(menu)) return;
            try
            {
                bool cached = _menuControls[menu] != null;
                var start = System.Diagnostics.Stopwatch.GetTimestamp();
                LoadMenu(menu);
                MenuHighlighter.Margin = button.Margin;
                if (Dictionary.toggleState["Debug Mode"])
                    LogManager.Log(LogManager.LogLevel.Info,
                        $"Opened {menu} ({(cached ? "cached" : "first visit")}) in {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms");
            }
            catch (Exception ex)
            {
                LogManager.Log(LogManager.LogLevel.Error, $"无法打开 {menu}。{ex.Message}", true);
            }
        }

        #endregion

        #region Toggle Actions

        internal void Toggle_Action(string title)
        {
            var actions = new Dictionary<string, Action>
            {
                ["FOV"] = () =>
                {
                    FOVWindow.Visibility = GetToggleVisibility(title);
                    // Force reposition when showing the window
                    if (Dictionary.toggleState[title])
                    {
                        FOVWindow.ForceReposition();
                    }
                },
                ["Sticky Aim"] = () => UpdateSliderVisibility(uiManager),
                ["Show Detected Player"] = () =>
                {
                    ShowHideDPWindow();
                    DPWindow.DetectedPlayerFocus.Visibility = GetToggleVisibility(title, true);
                    // Force reposition when showing the window
                    if (Dictionary.toggleState[title])
                    {
                        DPWindow.ForceReposition();
                    }
                },
                ["Show AI Confidence"] = () => DPWindow.DetectedPlayerConfidence.Visibility = GetToggleVisibility(title, true),
                ["Mouse Background Effect"] = () => { if (!Dictionary.toggleState[title]) RotaryGradient.Angle = 0; },
                ["UI TopMost"] = () => Topmost = Dictionary.toggleState[title],
                ["StreamGuard"] = () =>
                {
                    StreamGuardManager.ApplyStreamGuardToAllWindows(Dictionary.toggleState[title]);
                },
                ["EMA Smoothening"] = () =>
                {
                    MouseManager.IsEMASmoothingEnabled = Dictionary.toggleState[title];
                },
                ["X Axis Percentage Adjustment"] = () => UpdateSliderVisibility(uiManager),
                ["Y Axis Percentage Adjustment"] = () => UpdateSliderVisibility(uiManager),
                ["RCS Enabled"] = () => RcsCoordinator.Instance.NotifyStatusChanged(),
                ["RCS GSI Auto Detect"] = () => RcsCoordinator.Instance.NotifyStatusChanged(),
                ["RCS Smart Synergy"] = () => RcsCoordinator.Instance.NotifyStatusChanged(),
                ["RCS Aim With Follow Dot"] = () => RcsCoordinator.Instance.NotifyStatusChanged(),
                ["RCS Crop Follow Dot"] = () => RcsCoordinator.Instance.NotifyStatusChanged(),
                ["Follow RCS"] = () =>
                {
                    if (Dictionary.toggleState[title])
                    {
                        UpdateFollowRcsStyle();
                        FollowRcsOverlay.Show();
                        FollowRcsOverlay.ForceReposition();
                    }
                    else
                    {
                        FollowRcsOverlay.Hide();
                    }
                }
            };

            if (actions.TryGetValue(title, out var action))
            {
                action();
            }
        }
        private static void UpdateSliderVisibility(UI uiManager)
        {
            bool useYPercent = Dictionary.toggleState["Y Axis Percentage Adjustment"];
            bool useXPercent = Dictionary.toggleState["X Axis Percentage Adjustment"];

            // Null checks in case AimMenu hasn't been loaded yet
            UpdateStickySliderVisibility(uiManager);

            if (uiManager.S_YOffset != null)
                uiManager.S_YOffset.Visibility = useYPercent ? Visibility.Collapsed : Visibility.Visible;
            if (uiManager.S_YOffsetPercent != null)
                uiManager.S_YOffsetPercent.Visibility = useYPercent ? Visibility.Visible : Visibility.Collapsed;

            if (uiManager.S_XOffset != null)
                uiManager.S_XOffset.Visibility = useXPercent ? Visibility.Collapsed : Visibility.Visible;
            if (uiManager.S_XOffsetPercent != null)
                uiManager.S_XOffsetPercent.Visibility = useXPercent ? Visibility.Visible : Visibility.Collapsed;
        }

        private Visibility GetToggleVisibility(string title, bool collapsed = false) =>
            Dictionary.toggleState[title]
                ? Visibility.Visible
                : (collapsed ? Visibility.Collapsed : Visibility.Hidden);

        private static void ShowHideDPWindow()
        {
            if (Dictionary.toggleState["Show Detected Player"])
            {
                DPWindow.Show();
                // Force reposition when showing
                DPWindow.ForceReposition();
            }
            else
            {
                DPWindow.Hide();
            }
        }

        #endregion

        #region UI Helper Methods

        public void UpdateToggleUI(AToggle toggle, bool isEnabled)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                if (isEnabled)
                    toggle.EnableSwitch();
                else
                    toggle.DisableSwitch();
            });
        }

        public ComboBoxItem AddDropdownItem(ADropdown dropdown, string title)
        {
            var dropdownitem = new ComboBoxItem
            {
                Content = global::Other.Localization.T(title),
                Tag = title,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0)),
                FontFamily = TryFindResource("Atkinson Hyperlegible") as FontFamily
            };

            dropdownitem.Selected += (s, e) =>
            {
                Dictionary.dropdownState[dropdown.SettingKey] = title;
            };

            dropdown.DropdownBox.Items.Add(dropdownitem);
            return dropdownitem;
        }

        #endregion

        #region Keybind Handling

        private void ListenForKeybinds()
        {
            bindingManager.OnBindingPressed += HandleKeybindPressed;
            bindingManager.OnBindingReleased += HandleKeybindReleased;
        }

        private void HandleKeybindPressed(string bindingId)
        {
            var handlers = new Dictionary<string, Action>
            {
                ["Model Switch Keybind"] = HandleModelSwitch,
                ["Dynamic FOV Keybind"] = () => ApplyDynamicFOV(true),
                ["Emergency Stop Keybind"] = HandleEmergencyStop,
                ["RCS Toggle Keybind"] = () => ToggleRcsFeature("RCS Enabled", uiManager.T_RcsEnabled),
                ["RCS Auto Detect Keybind"] = () => ToggleRcsFeature("RCS GSI Auto Detect", uiManager.T_RcsGsiAutoDetect)
            };

            handlers.GetValueOrDefault(bindingId)?.Invoke();
        }

        private void ToggleRcsFeature(string key, AToggle? toggle)
        {
            bool next = !Convert.ToBoolean(Dictionary.toggleState[key]);
            Dictionary.toggleState[key] = next;
            if (toggle != null)
                UpdateToggleUI(toggle, next);
            Toggle_Action(key);
        }

        private void HandleKeybindReleased(string bindingId)
        {
            var handlers = new Dictionary<string, Action>
            {
                ["Dynamic FOV Keybind"] = () => ApplyDynamicFOV(false)
            };

            handlers.GetValueOrDefault(bindingId)?.Invoke();
        }

        private void HandleModelSwitch()
        {
            if (!Dictionary.toggleState["Enable Model Switch Keybind"] || FileManager.CurrentlyLoadingModel)
                return;

            if (_menuControls["ModelMenu"] is ModelMenuControl modelMenu)
            {
                var modelListBox = modelMenu.ModelListBoxControl;
                modelListBox.SelectedIndex = (modelListBox.SelectedIndex >= 0 &&
                    modelListBox.SelectedIndex < modelListBox.Items.Count - 1)
                    ? modelListBox.SelectedIndex + 1
                    : 0;
            }
        }

        private void ApplyDynamicFOV(bool apply)
        {
            if (!Dictionary.toggleState["Dynamic FOV"])
            {
                FOVWindow.Circle.BeginAnimation(FrameworkElement.WidthProperty, null);
                FOVWindow.Circle.BeginAnimation(FrameworkElement.HeightProperty, null);
                FOVWindow.RectangleShape.BeginAnimation(FrameworkElement.WidthProperty, null);
                FOVWindow.RectangleShape.BeginAnimation(FrameworkElement.HeightProperty, null);

                FOVWindow.UpdateFOVSize(ActualFOV);
                return;
            }
            var targetSize = apply ? Convert.ToDouble(Dictionary.sliderSettings["Dynamic FOV Size"]) : ActualFOV;
            Dictionary.sliderSettings["FOV Size"] = targetSize;
            AnimateFOVSize(targetSize);
        }
        private void AnimateFOVSize(double targetSize)
        {
            var duration = TimeSpan.FromMilliseconds(500);
            var dpi = VisualTreeHelper.GetDpi(FOVWindow);
            double width = targetSize / dpi.DpiScaleX, height = targetSize / dpi.DpiScaleY;
            Animator.WidthShift(duration, FOVWindow.Circle, FOVWindow.Circle.ActualWidth, width);
            Animator.HeightShift(duration, FOVWindow.Circle, FOVWindow.Circle.ActualHeight, height);
            Animator.WidthShift(duration, FOVWindow.RectangleShape, FOVWindow.RectangleShape.ActualWidth, width);
            Animator.HeightShift(duration, FOVWindow.RectangleShape, FOVWindow.RectangleShape.ActualHeight, height);
        }
        private void HandleEmergencyStop()
        {
            var features = new[] { "Aim Assist", "Constant AI Tracking", "Auto Trigger", "RCS Enabled", "RCS GSI Auto Detect", "Follow RCS" };
            var toggles = new[] { uiManager.T_AimAligner, uiManager.T_ConstantAITracking, uiManager.T_AutoTrigger, uiManager.T_RcsEnabled, uiManager.T_RcsGsiAutoDetect, uiManager.T_FollowRcs };

            for (int i = 0; i < features.Length; i++)
            {
                Dictionary.toggleState[features[i]] = false;
                if (toggles[i] is { } toggle)
                    UpdateToggleUI(toggle, false);
            }
            FollowRcsOverlay.Hide();
            RcsCoordinator.Instance.NotifyStatusChanged();
            LogManager.Log(LogManager.LogLevel.Info, "[紧急停止快捷键] 已关闭所有 AI 与压枪功能。", true);
        }

        #endregion

        #region UI Effects

        private void Main_Background_Gradient(object sender, MouseEventArgs e)
        {
            if (!Dictionary.toggleState["Mouse Background Effect"]) return;

            var translatedMousePos = e.GetPosition(MainBorder);

            var targetAngle = Math.Atan2(
                translatedMousePos.Y - (MainBorder.ActualHeight * 0.5),
                translatedMousePos.X - (MainBorder.ActualWidth * 0.5)) * (180 / Math.PI);

            _currentGradientAngle = CalculateSmoothedAngle(targetAngle);
            RotaryGradient.Angle = _currentGradientAngle;
        }

        private double CalculateSmoothedAngle(double targetAngle)
        {
            const double fullCircle = 360;
            const double halfCircle = 180;
            const double clamp = 1;

            var angleDifference = (targetAngle - _currentGradientAngle + fullCircle) % fullCircle;
            if (angleDifference > halfCircle)
                angleDifference -= fullCircle;

            var clampedDifference = Math.Max(Math.Min(angleDifference, clamp), -clamp);
            return (_currentGradientAngle + clampedDifference + fullCircle) % fullCircle;
        }

        #endregion
    }
}
