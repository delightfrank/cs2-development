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
        #region Managers and Windows

        // Core managers (lazy-loaded)
        private readonly Lazy<InputBindingManager> _bindingManager = new(() => new InputBindingManager());
        private static readonly Lazy<GithubManager> _githubManager = new(() => new GithubManager());
        private readonly Lazy<UI> _uiManager = new(() => new UI());
        private Lazy<FileManager>? _fileManager;

        // Windows
        private static readonly Lazy<FOV> _fovWindow = new(() =>
        {
            var window = new FOV();
            // Force immediate reposition to current display
            window.ForceReposition();
            return window;
        });

        private static readonly Lazy<DetectedPlayerWindow> _dpWindow = new(() =>
        {
            var window = new DetectedPlayerWindow();
            // Force immediate reposition to current display
            window.ForceReposition();
            return window;
        });

        private static readonly Lazy<FollowRcsWindow> _followRcsWindow = new(() =>
        {
            var window = new FollowRcsWindow();
            window.ForceReposition();
            return window;
        });

        // Public accessors
        internal InputBindingManager bindingManager => _bindingManager.Value;
        internal FileManager fileManager => _fileManager?.Value ?? throw new InvalidOperationException("FileManager not initialized");
        public static FOV FOVWindow => _fovWindow.Value;
        public static DetectedPlayerWindow DPWindow => _dpWindow.Value;
        public static FollowRcsWindow FollowRcsOverlay => _followRcsWindow.Value;
        public static GithubManager githubManager => _githubManager.Value;
        public UI uiManager => _uiManager.Value;

        #endregion

        #region UI State
        public SettingsMenuControl? SettingsMenuControlInstance { get; set; }
        internal Dictionary<string, AToggle> toggleInstances = new();
        private readonly Dictionary<string, UserControl?> _menuControls = new();
        private string _currentMenu = "AimMenu";
        public double ActualFOV { get; set; } = 640;
        private double _currentGradientAngle;
        private bool _performanceHelperOpen;

        // Menu names constant
        private static readonly string[] MenuNames = { "AimMenu", "ModelMenu", "SettingsMenu", "RcsMenu", "AboutMenu" };

        #endregion

        #region Initialization

        public MainWindow()
        {
            InitializeComponent();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                SaveDictionary.EnsureDirectoriesExist();

                InitializeMenus();
                InitializeFileManagerEarly();

                // Load configurations BEFORE loading any menus
                // This ensures minimize states are loaded from file before menu initialization
                await LoadConfigurationsAsync();

                // Now load the initial menu - it will use the loaded minimize states
                LoadInitialMenu();

                // Continue with the rest of initialization
                InitializeApplication();
                ApplyThemeGradients();
                ThemeManager.LoadMediaSettings();
            }
            catch (Exception ex)
            {
                ShowError($"Error during startup: {ex.Message}", ex);
            }
        }

        private void InitializeMenus()
        {
            foreach (var menu in MenuNames)
            {
                _menuControls[menu] = null;
            }
        }

        private void InitializeFileManagerEarly()
        {
            var modelMenu = new ModelMenuControl();
            modelMenu.Initialize(this);
            _menuControls["ModelMenu"] = modelMenu;
            InitializeFileManager(modelMenu);
        }

        private void LoadInitialMenu()
        {
            LoadMenu("AimMenu");
            // Don't call UpdateSliderVisibility here - it would override collapsed menu states
            // Visibility is handled by the toggle click actions when user interacts with toggles
        }

        private void InitializeApplication()
        {
            CheckRunningFromTemp();

            // Initialize DisplayManager FIRST before anything else that depends on display info
            DisplayManager.Initialize();

            // Now that DisplayManager is initialized, we can create windows
            InitializeWindows();

            EnsureRequiredFiles();

            SetupKeybindings();
            ConfigurePropertyChangers();
            ApplyInitialSettings();
            ListenForKeybinds();
            RcsCoordinator.Instance.Start();
        }

        private void CheckRunningFromTemp()
        {
            if (Directory.GetCurrentDirectory().Contains("Temp"))
            {
                MessageBox.Show(
                    "检测到你似乎正在压缩包内直接运行 Aimmy。\n" +
                    "请先将全部文件解压后再运行，否则软件将无法正常工作。\n\n谢谢。",
                    "Aimmy V2");
            }
        }

        private void InitializeWindows()
        {
            // Create windows but don't show them yet
            var fov = FOVWindow;  // This triggers lazy initialization
            var dpw = DPWindow;   // This triggers lazy initialization
            var rcsOverlay = FollowRcsOverlay;

            // Ensure they're positioned on the current display
            fov.ForceReposition();
            dpw.ForceReposition();
            rcsOverlay.ForceReposition();

            // Set references in Dictionary
            Dictionary.DetectedPlayerOverlay = dpw;
            Dictionary.FOVWindow = fov;
            Dictionary.FollowRcsOverlay = rcsOverlay;
        }

        private void EnsureRequiredFiles()
        {
            var labelsPath = "bin\\labels\\labels.txt";
            var labelsDir = Path.GetDirectoryName(labelsPath);

            // Ensure the directory exists
            if (!string.IsNullOrEmpty(labelsDir) && !Directory.Exists(labelsDir))
            {
                Directory.CreateDirectory(labelsDir);
            }

            // Create the file if it doesn't exist
            if (!File.Exists(labelsPath))
            {
                File.WriteAllText(labelsPath, "Enemy");
            }
        }

        private async Task LoadConfigurationsAsync()
        {
            // Run non-UI operations in background
            await Task.Run(() =>
            {
                // Load configurations that don't create UI
                var configs = new[]
                {
                    (Dictionary.minimizeState, "bin\\minimize.cfg"),
                    (Dictionary.bindingSettings, "bin\\binding.cfg"),
                    (Dictionary.colorState, "bin\\colors.cfg"),
                    (Dictionary.filelocationState, "bin\\filelocations.cfg"),
                    (Dictionary.dropdownState, "bin\\dropdown.cfg"),
                    (Dictionary.toggleState, "bin\\toggles.cfg")
                };

                foreach (var (dict, path) in configs)
                {
                    SaveDictionary.LoadJSON(dict, path);
                }
            });

            // Load these on UI thread since they might show notifications
            LoadConfig();
            ApplyThemeColorFromConfig();
        }


        private void ApplyThemeColorFromConfig()
        {
            if (Dictionary.colorState.TryGetValue("Theme Color", out var themeColor))
            {
                var colorString = themeColor?.ToString();
                if (!string.IsNullOrEmpty(colorString))
                {
                    try
                    {
                        ThemeManager.SetThemeColor(colorString);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        private void SetupKeybindings()
        {
            var keybinds = new[]
            {
                "Aim Keybind", "Second Aim Keybind", "Dynamic FOV Keybind",
                "Emergency Stop Keybind", "Model Switch Keybind",
                "RCS Toggle Keybind", "RCS Auto Detect Keybind"
            };

            foreach (var keybind in keybinds)
            {
                bindingManager.SetupDefault(keybind, Dictionary.bindingSettings[keybind].ToString());
            }
        }

        private void ConfigurePropertyChangers()
        {
            PropertyChanger.ReceiveNewConfig = LoadConfig;
        }

        private void ApplyInitialSettings()
        {
            // FOV settings
            ActualFOV = Convert.ToDouble(Dictionary.sliderSettings["FOV Size"]);
            PropertyChanger.PostNewFOVSize(ActualFOV);
            PropertyChanger.PostColor((Color)ColorConverter.ConvertFromString(Dictionary.colorState["FOV Color"].ToString()));

            // Detected player window settings
            var dpSettings = new[]
            {
                ("Detected Player Color", (Action<object>)(c => PropertyChanger.PostDPColor((Color)c))),
                ("AI Confidence Font Size", (Action<object>)(s => PropertyChanger.PostDPFontSize((int)(double)s))),
                ("Corner Radius", (Action<object>)(r => PropertyChanger.PostDPWCornerRadius((int)(double)r))),
                ("Border Thickness", (Action<object>)(t => PropertyChanger.PostDPWBorderThickness((double)t))),
                ("Opacity", (Action<object>)(o => PropertyChanger.PostDPWOpacity((double)o)))
            };

            foreach (var (key, action) in dpSettings)
            {
                if (key.Contains("Color"))
                {
                    action(ColorConverter.ConvertFromString(Dictionary.colorState[key].ToString()));
                }
                else
                {
                    action(Convert.ToDouble(Dictionary.sliderSettings[key]));
                }
            }

            UpdateFollowRcsStyle();
        }

        internal void UpdateFollowRcsStyle()
        {
            var color = Colors.Blue;
            if (Dictionary.colorState.TryGetValue("Follow RCS Color", out var colorVal))
            {
                try
                {
                    color = (Color)ColorConverter.ConvertFromString(colorVal?.ToString() ?? "#FF0066FF");
                }
                catch { }
            }
            FollowRcsOverlay.UpdateStyle(AimSettings.FollowRcsDotSize, color);
        }

        private void UpdateAboutSpecs(AboutMenuControl aboutMenu)
        {
            aboutMenu.AboutSpecsControl.Content = "Loading system specs...";

            Task.Run(() =>
            {
                var specs = $"{GetProcessorName()} • {GetVideoControllerName()} • {GetFormattedMemorySize()}GB RAM";
                Dispatcher.Invoke(() => aboutMenu.AboutSpecsControl.Content = specs);
            });
        }

        private void ShowError(string message, Exception ex)
        {
            MessageBox.Show($"{message}\n\n堆栈信息: {ex.StackTrace}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void ApplyThemeGradients()
        {
            if (!Dictionary.colorState.TryGetValue("Theme Color", out var themeColor)) return;

            var colorString = themeColor?.ToString();
            if (string.IsNullOrEmpty(colorString)) return;

            try
            {
                var color = (Color)ColorConverter.ConvertFromString(colorString);

                var gradientMappings = new Dictionary<string, Func<Color, Color>>
                {
                    ["GradientThemeStop"] = c => Color.FromRgb((byte)(c.R * 0.3), (byte)(c.G * 0.3), (byte)(c.B * 0.3)),
                    ["HighlighterGradient1"] = c => c,
                    ["HighlighterGradient2"] = c => Color.FromArgb(102, c.R, c.G, c.B)
                };

                foreach (var (elementName, colorTransform) in gradientMappings)
                {
                    if (FindName(elementName) is GradientStop gradientStop)
                    {
                        gradientStop.Color = colorTransform(color);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private void InitializeFileManager(ModelMenuControl modelMenu)
        {
            FileManager.ModelLoaded -= OnModelLoaded;
            FileManager.ModelLoaded += OnModelLoaded;

            if (_fileManager == null)
            {
                _fileManager = new Lazy<FileManager>(() => new FileManager(
                    modelMenu.ModelListBoxControl,
                    modelMenu.SelectedModelNotifierControl,
                    modelMenu.ConfigsListBoxControl,
                    modelMenu.SelectedConfigNotifierControl));

                try
                {
                    var fm = _fileManager.Value;
                }
                catch (Exception)
                {
                }
            }
        }

        private void OnModelLoaded(AIManager manager)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => OnModelLoaded(manager));
                return;
            }

            if (!PerformanceHelperState.ShouldPrompt())
            {
                return;
            }

            ShowPerformanceHelper(manager, PerformanceHelperWindow.LaunchMode.CompactPrompt);
        }

        internal void ShowPerformanceHelper()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(ShowPerformanceHelper);
                return;
            }

            var manager = FileManager.AIManager;
            if (manager == null || !manager.IsLoaded)
            {
                LogManager.Log(LogManager.LogLevel.Warning, "请先加载一个模型再打开性能调优助手。", true, 3000);
                return;
            }

            ShowPerformanceHelper(manager, PerformanceHelperWindow.LaunchMode.FullHelper);
        }

        private void ShowPerformanceHelper(AIManager manager, PerformanceHelperWindow.LaunchMode launchMode)
        {
            if (_performanceHelperOpen ||
                !ReferenceEquals(FileManager.AIManager, manager) ||
                !manager.IsLoaded)
            {
                return;
            }

            _performanceHelperOpen = true;
            try
            {
                var helper = new PerformanceHelperWindow(this, manager, launchMode)
                {
                    Owner = this
                };
                helper.ShowDialog();
            }
            finally
            {
                _performanceHelperOpen = false;
            }
        }

        internal async Task<bool> ChangeImageSizeAsync(string newSize)
        {
            if (string.IsNullOrWhiteSpace(newSize))
                return false;

            newSize = newSize.Trim();
            if (!int.TryParse(newSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out int requestedSize))
                return false;

            await FileManager.ModelOperationLock.WaitAsync();
            FileManager.CurrentlyLoadingModel = true;
            string? previousSize = null;
            string? loadedModel = null;
            string? modelPath = null;

            try
            {
                if (FileManager.AIManager == null || Dictionary.lastLoadedModel == "N/A")
                {
                    Dictionary.dropdownState["Image Size"] = newSize;
                    SettingsMenuControlInstance?.UpdateImageSizeDropdown(newSize);
                    LogManager.Log(LogManager.LogLevel.Info, $"推理图像尺寸已设为 {newSize}x{newSize}（尚未加载模型）", true, 2000);
                    return true;
                }

                previousSize = Dictionary.dropdownState["Image Size"];
                loadedModel = Dictionary.lastLoadedModel;
                modelPath = Path.Combine("bin/models", loadedModel);
                AIManager managerToReplace = FileManager.AIManager;
                LogManager.Log(LogManager.LogLevel.Info, $"Image size changing to {newSize}");

                managerToReplace.RequestSizeChange(requestedSize);
                await Task.Delay(100);

                FileManager.AIManager = null;
                managerToReplace.Dispose();

                Dictionary.dropdownState["Image Size"] = newSize;

                var manager = new AIManager(modelPath);
                bool loaded = await manager.InitializationTask;

                if (loaded)
                {
                    FileManager.AIManager = manager;
                    Dictionary.lastLoadedModel = loadedModel;
                    string actualSize = AimSettings.ImageSize.ToString(CultureInfo.InvariantCulture);
                    Dictionary.dropdownState["Image Size"] = actualSize;
                    SettingsMenuControlInstance?.UpdateImageSizeDropdown(actualSize);

                    if (actualSize == newSize)
                    {
                        LogManager.Log(LogManager.LogLevel.Info, $"已将推理图像尺寸切换为 {actualSize}x{actualSize}", true, 2000);
                        return true;
                    }

                    LogManager.Log(
                        LogManager.LogLevel.Warning,
                        $"Model loaded at {actualSize}x{actualSize}; requested {newSize}x{newSize} was not applied.",
                        true,
                        5000);
                    return false;
                }

                manager.Dispose();
                FileManager.AIManager = null;
                Dictionary.dropdownState["Image Size"] = previousSize;
                SettingsMenuControlInstance?.UpdateImageSizeDropdown(previousSize);
                LogManager.Log(LogManager.LogLevel.Error, $"模型无法以 {newSize}x{newSize} 重新加载，已恢复为 {previousSize}x{previousSize}。", true, 5000);

                var restoredManager = new AIManager(modelPath);
                if (await restoredManager.InitializationTask)
                {
                    FileManager.AIManager = restoredManager;
                    Dictionary.lastLoadedModel = loadedModel;
                    string actualSize = AimSettings.ImageSize.ToString(CultureInfo.InvariantCulture);
                    Dictionary.dropdownState["Image Size"] = actualSize;
                    SettingsMenuControlInstance?.UpdateImageSizeDropdown(actualSize);
                }
                else
                {
                    restoredManager.Dispose();
                    FileManager.AIManager = null;
                    Dictionary.lastLoadedModel = "N/A";
                }
                return false;
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrWhiteSpace(previousSize))
                {
                    Dictionary.dropdownState["Image Size"] = previousSize;
                    SettingsMenuControlInstance?.UpdateImageSizeDropdown(previousSize);
                }

                LogManager.Log(LogManager.LogLevel.Error, $"切换图像尺寸失败: {ex.Message}", true, 5000);
                if (FileManager.AIManager == null &&
                    !string.IsNullOrWhiteSpace(modelPath) &&
                    File.Exists(modelPath))
                {
                    try
                    {
                        var restoredManager = new AIManager(modelPath);
                        if (await restoredManager.InitializationTask)
                        {
                            FileManager.AIManager = restoredManager;
                            if (!string.IsNullOrWhiteSpace(loadedModel))
                            {
                                Dictionary.lastLoadedModel = loadedModel;
                            }

                            string actualSize = AimSettings.ImageSize.ToString(CultureInfo.InvariantCulture);
                            Dictionary.dropdownState["Image Size"] = actualSize;
                            SettingsMenuControlInstance?.UpdateImageSizeDropdown(actualSize);
                        }
                        else
                        {
                            restoredManager.Dispose();
                            FileManager.AIManager = null;
                            Dictionary.lastLoadedModel = "N/A";
                        }
                    }
                    catch
                    {
                        Dictionary.lastLoadedModel = "N/A";
                    }
                }

                return false;
            }
            finally
            {
                FileManager.CurrentlyLoadingModel = false;
                FileManager.ModelOperationLock.Release();
            }
        }

        internal async Task<bool> ApplyPerformanceRecommendationAsync(PerformanceRecommendation recommendation)
        {
            if (recommendation.CanChangeImageSize &&
                recommendation.SuggestedImageSize != AimSettings.ImageSize)
            {
                bool changed = await ChangeImageSizeAsync(recommendation.SuggestedImageSize.ToString());
                if (!changed)
                    return false;
            }

            Dictionary.sliderSettings["AI FPS Limit"] = recommendation.SuggestedFpsLimit;
            if (uiManager.S_AIFpsLimit != null)
            {
                uiManager.S_AIFpsLimit.Slider.Value = recommendation.SuggestedFpsLimit;
            }

            return true;
        }

        #endregion

        #region Window Events

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();
        private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_fileManager?.IsValueCreated == true)
            {
                fileManager.InQuittingState = true;
            }

            DisableAllFeatures();
            CloseWindows();
            CleanupDrivers();

            // Dispose menu controls to save their states
            if (_menuControls["AimMenu"] is AimMenuControl aimMenu)
                aimMenu.Dispose();

            if (_menuControls["SettingsMenu"] is SettingsMenuControl settingsMenu)
                settingsMenu.Dispose();

            if (_menuControls["RcsMenu"] is RcsMenuControl rcsMenu)
                rcsMenu.Dispose();

            RcsCoordinator.Instance.Dispose();

            SaveAllConfigurations();
            FileManager.AIManager?.Dispose();

            // Clean up display manager
            DisplayManager.Dispose();

            Application.Current.Shutdown();
        }

        private void DisableAllFeatures()
        {
            var features = new[] { "Aim Assist", "FOV", "Show Detected Player", "RCS Enabled", "Follow RCS" };
            foreach (var feature in features)
            {
                Dictionary.toggleState[feature] = false;
            }
        }

        private void CloseWindows()
        {
            FOVWindow.Close();
            DPWindow.Close();
            FollowRcsOverlay.Close();
        }

        private void CleanupDrivers()
        {
            if (Dictionary.dropdownState.TryGetValue("Mouse Movement Method", out var method) &&
                method?.ToString() == "LG HUB")
            {
                LGMouse.Close();
            }
        }

        private void SaveAllConfigurations()
        {
            Dictionary.colorState["Theme Color"] = ThemeManager.GetThemeColorHex();

            SaveDictionary.WriteJSON(Dictionary.sliderSettings
                .Concat(Dictionary.dropdownState)
                //.Where(kvp => kvp.Key != "Screen Capture Method")
                .GroupBy(kvp => kvp.Key)
                .ToDictionary(g => g.Key, g => g
                .First().Value));
            SaveDictionary.WriteJSON(Dictionary.minimizeState, "bin\\minimize.cfg");
            SaveDictionary.WriteJSON(Dictionary.bindingSettings, "bin\\binding.cfg");
            SaveDictionary.WriteJSON(Dictionary.dropdownState, "bin\\dropdown.cfg");
            SaveDictionary.WriteJSON(Dictionary.colorState, "bin\\colors.cfg");
            SaveDictionary.WriteJSON(Dictionary.filelocationState, "bin\\filelocations.cfg");
            SaveDictionary.WriteJSON(Dictionary.toggleState, "bin\\toggles.cfg");
        }

        #endregion


    }

    #region Extension Methods

    internal static class DictionaryExtensions
    {
        public static T GetValueOrDefault<T>(this Dictionary<string, T> dictionary, string key, T defaultValue) =>
            dictionary.TryGetValue(key, out var value) ? value : defaultValue;

        public static T GetValueOrDefault<T>(this Dictionary<string, dynamic> dictionary, string key, T defaultValue)
        {
            if (dictionary.TryGetValue(key, out var value))
            {
                try
                {
                    return (T)Convert.ChangeType(value, typeof(T));
                }
                catch
                {
                    return defaultValue;
                }
            }
            return defaultValue;
        }
    }

    #endregion
}
