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
        #region Configuration Management

        private void LoadDropdownStates()
        {
            RestoreCommonDropdowns();
            uiManager.D_ScreenCaptureMethod?.RestoreSelection();
            UpdatePredictionSliderVisibility();
            UpdateAimAssistSliderVisibility();
            UpdateAimConfigSliderVisibility();
        }

        internal static void ApplyConfigLoadDefaults(IDictionary<string, dynamic> sliderSettings)
        {
            sliderSettings["AI FPS Limit"] = 0;
            sliderSettings["Sticky Aim Grace"] = StickyAimSelector.DefaultGraceMilliseconds;
            sliderSettings["Lock Strictness"] = StickyAimSelector.DefaultMaxMatchCost;
            sliderSettings["Lock Rescue Confidence"] = AimSettings.DefaultRescueRatio;
            sliderSettings["NMS IoU Threshold"] = PredictionFilter.DefaultNmsIou;
        }

        private void LoadConfig(string path = "bin\\configs\\Default.cfg", bool loading_from_configlist = false)
        {
            ApplyConfigLoadDefaults(Dictionary.sliderSettings);
            SaveDictionary.LoadJSON(Dictionary.sliderSettings, path);
            Dictionary.sliderSettings["Lock Strictness"] = AimSettings.StickyMaxMatchCost;
            Dictionary.sliderSettings["Lock Rescue Confidence"] = AimSettings.StickyRescueFloorRatio;
            Dictionary.sliderSettings["NMS IoU Threshold"] = AimSettings.NmsIouThreshold;
            SaveDictionary.LoadJSON(Dictionary.dropdownState, path);

            if (!loading_from_configlist || _menuControls["AimMenu"] == null)
                return;

            try
            {
                ShowSuggestedModelIfSpecified();
                ApplyConfigToSliders();
                ApplyConfigToDropdowns();
            }
            catch (Exception e)
            {
                MessageBox.Show($"加载配置失败，可能是配置文件已过时：\n{e}");
            }
        }

        private void ShowSuggestedModelIfSpecified()
        {
            if (Dictionary.sliderSettings.TryGetValue("Suggested Model", out var model))
            {
                var suggestedModel = model?.ToString() ?? "N/A";
                if (suggestedModel != "N/A" && !string.IsNullOrEmpty(suggestedModel))
                {
                    MessageBox.Show(
                        $"该配置作者建议搭配使用以下模型：\n{suggestedModel}",
                        "推荐模型 - Aimmy");
                }
            }
        }

        private void ApplyConfigToSliders()
        {
            var sliderConfigs = new[]
            {
                ("FOV Size", uiManager.S_FOVSize, 640.0),
                ("Mouse Sensitivity (+/-)", uiManager.S_MouseSensitivity, 0.8),
                ("AI FPS Limit", uiManager.S_AIFpsLimit, 0.0),
                ("Mouse Jitter", uiManager.S_MouseJitter, 0.0),
                ("Sticky Aim Threshold", uiManager.S_StickyAimThreshold, 50),
                ("Sticky Aim Grace", uiManager.S_StickyAimGrace, StickyAimSelector.DefaultGraceMilliseconds),
                ("Lock Strictness", uiManager.S_LockStrictness, StickyAimSelector.DefaultMaxMatchCost),
                ("Lock Rescue Confidence", uiManager.S_LockRescueConfidence, AimSettings.DefaultRescueRatio),
                ("EMA Smoothening", uiManager.S_EMASmoothing, 0.5),
                ("Y Offset (Up/Down)", uiManager.S_YOffset, 0.0),
                ("X Offset (Left/Right)", uiManager.S_XOffset, 0.0),
                ("Y Offset (%)", uiManager.S_YOffsetPercent, 0.0),
                ("X Offset (%)", uiManager.S_XOffsetPercent, 0.0),
                ("Auto Trigger Delay", uiManager.S_AutoTriggerDelay, 0.25),
                ("AI Minimum Confidence", uiManager.S_AIMinimumConfidence, 50.0),
                ("Kalman Lead Time", uiManager.S_KalmanLeadTime, 0.10),
                ("WiseTheFox Lead Time", uiManager.S_WiseTheFoxLeadTime, 0.15),
                ("Shalloe Lead Multiplier", uiManager.S_ShalloeLeadMultiplier, 3.0),
                ("RCS Follow Dot Scale", uiManager.S_RcsFollowDotScale, 1.0)
            };

            ApplySliderValues(sliderConfigs, Dictionary.sliderSettings);
        }


        private void ApplyConfigToDropdowns()
        {
            RestoreCommonDropdowns();
            uiManager.D_MovementPath?.RestoreSelection();
            uiManager.D_TracerPosition?.RestoreSelection();
            uiManager.D_TargetClass?.RestoreSelection();
            UpdatePredictionSliderVisibility();
        }

        public void UpdatePredictionSliderVisibility()
        {
            // Hide all prediction sliders first
            if (uiManager.S_KalmanLeadTime != null)
                uiManager.S_KalmanLeadTime.Visibility = Visibility.Collapsed;
            if (uiManager.S_WiseTheFoxLeadTime != null)
                uiManager.S_WiseTheFoxLeadTime.Visibility = Visibility.Collapsed;
            if (uiManager.S_ShalloeLeadMultiplier != null)
                uiManager.S_ShalloeLeadMultiplier.Visibility = Visibility.Collapsed;

            // Don't show sliders if Predictions section is collapsed
            if (Dictionary.minimizeState.TryGetValue("Predictions", out var collapsed) && collapsed == true)
                return;

            // Get selected method from actual dropdown selection
            var selectedItem = uiManager.D_PredictionMethod?.DropdownBox?.SelectedItem as ComboBoxItem;
            string selectedMethod = ADropdown.GetOptionValue(selectedItem) ?? "";

            // Show only the relevant slider based on selected method
            switch (selectedMethod)
            {
                case "Kalman Filter":
                    if (uiManager.S_KalmanLeadTime != null)
                        uiManager.S_KalmanLeadTime.Visibility = Visibility.Visible;
                    break;
                case "Shall0e's Prediction":
                    if (uiManager.S_ShalloeLeadMultiplier != null)
                        uiManager.S_ShalloeLeadMultiplier.Visibility = Visibility.Visible;
                    break;
                case "wisethef0x's EMA Prediction":
                    if (uiManager.S_WiseTheFoxLeadTime != null)
                        uiManager.S_WiseTheFoxLeadTime.Visibility = Visibility.Visible;
                    break;
            }
        }

        public void UpdateAimAssistSliderVisibility() => UpdateStickySliderVisibility(uiManager);

        private static void UpdateStickySliderVisibility(UI uiManager)
        {
            bool collapsed = Dictionary.minimizeState.TryGetValue("Aim Assist", out var value) && value == true;
            var visibility = !collapsed && Dictionary.toggleState["Sticky Aim"] ? Visibility.Visible : Visibility.Collapsed;
            if (uiManager.S_StickyAimThreshold != null) uiManager.S_StickyAimThreshold.Visibility = visibility;
            if (uiManager.S_StickyAimGrace != null) uiManager.S_StickyAimGrace.Visibility = visibility;
            if (uiManager.S_LockStrictness != null) uiManager.S_LockStrictness.Visibility = visibility;
            if (uiManager.S_LockRescueConfidence != null) uiManager.S_LockRescueConfidence.Visibility = visibility;
        }

        public void UpdateAimConfigSliderVisibility()
        {
            // Don't show sliders if Aim Config section is collapsed
            if (Dictionary.minimizeState.TryGetValue("Aim Config", out var collapsed) && collapsed == true)
            {
                if (uiManager.S_YOffset != null) uiManager.S_YOffset.Visibility = Visibility.Collapsed;
                if (uiManager.S_YOffsetPercent != null) uiManager.S_YOffsetPercent.Visibility = Visibility.Collapsed;
                if (uiManager.S_XOffset != null) uiManager.S_XOffset.Visibility = Visibility.Collapsed;
                if (uiManager.S_XOffsetPercent != null) uiManager.S_XOffsetPercent.Visibility = Visibility.Collapsed;
                return;
            }

            // Y Axis: Show pixel offset when toggle is OFF, percentage offset when toggle is ON
            bool yPercentEnabled = Dictionary.toggleState["Y Axis Percentage Adjustment"];
            if (uiManager.S_YOffset != null)
                uiManager.S_YOffset.Visibility = yPercentEnabled ? Visibility.Collapsed : Visibility.Visible;
            if (uiManager.S_YOffsetPercent != null)
                uiManager.S_YOffsetPercent.Visibility = yPercentEnabled ? Visibility.Visible : Visibility.Collapsed;

            // X Axis: Show pixel offset when toggle is OFF, percentage offset when toggle is ON
            bool xPercentEnabled = Dictionary.toggleState["X Axis Percentage Adjustment"];
            if (uiManager.S_XOffset != null)
                uiManager.S_XOffset.Visibility = xPercentEnabled ? Visibility.Collapsed : Visibility.Visible;
            if (uiManager.S_XOffsetPercent != null)
                uiManager.S_XOffsetPercent.Visibility = xPercentEnabled ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplySliderValues((string key, ASlider? slider, double defaultValue)[] configs, Dictionary<string, dynamic> source)
        {
            foreach (var (key, slider, defaultValue) in configs)
            {
                if (slider != null && source.TryGetValue(key, out var value))
                {
                    slider.Slider.Value = Convert.ToDouble(value);
                }
                else if (slider != null)
                {
                    slider.Slider.Value = defaultValue;
                }
            }
        }

        private void RestoreCommonDropdowns()
        {
            uiManager.D_PredictionMethod?.RestoreSelection();
            uiManager.D_DetectionAreaType?.RestoreSelection();
            uiManager.D_AimingBoundariesAlignment?.RestoreSelection();
            uiManager.D_MouseMovementMethod?.RestoreSelection();
            uiManager.D_ImageSize?.RestoreSelection();
        }

        #endregion

        #region System Information

        private static string? GetProcessorName() => GetSpecs.GetSpecification("Win32_Processor", "Name");
        private static string? GetVideoControllerName() => GetSpecs.GetSpecification("Win32_VideoController", "Name");
        private static string? GetFormattedMemorySize()
        {
            var totalMemorySize = long.Parse(GetSpecs.GetSpecification("CIM_OperatingSystem", "TotalVisibleMemorySize")!);
            return Math.Round(totalMemorySize / (1024.0 * 1024.0), 0).ToString();
        }

        #endregion
    }
}
