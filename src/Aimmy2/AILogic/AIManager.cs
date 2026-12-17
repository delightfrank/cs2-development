using AILogic;
using Aimmy2.Class;
using Aimmy2.RCS;
using Class;
using InputLogic;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using Visuality;
using static AILogic.MathUtil;
using static Other.LogManager;

namespace Aimmy2.AILogic
{
    internal partial class AIManager : IDisposable
    {
        private static readonly TimeSpan BenchmarkWarmupMinimumDuration = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan BenchmarkWarmupMaximumDuration = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan BenchmarkSampleDuration = TimeSpan.FromSeconds(10);
        private const int BenchmarkWarmupMinimumInferences = 30;
        private const int BenchmarkStabilityWindow = 8;
        private const int DetectionHideDebounceMilliseconds = 20;

        #region Variables

        private int _currentImageSize;
        private readonly object _sizeLock = new object();
        private volatile bool _sizeChangePending = false;

        public void RequestSizeChange(int newSize)
        {
            lock (_sizeLock)
            {
                _sizeChangePending = true;
            }
        }

        // Dynamic properties instead of constants
        public int IMAGE_SIZE => _currentImageSize;

        private int NUM_DETECTIONS { get; set; } = 8400; // Will be set dynamically for dynamic models
        private bool IsDynamicModel { get; set; } = false;
        private IReadOnlyDictionary<string, NodeMetadata>? _sourceInputs;

        // Public static property to check if current loaded model is dynamic
        public static bool CurrentModelIsDynamic { get; private set; } = false;

        private int ModelFixedSize { get; set; } = 640; // Store the fixed size for non-dynamic models
        private int NUM_CLASSES { get; set; } = 1;

        private Dictionary<int, string> _modelClasses = new Dictionary<int, string>
        {
            { 0, "enemy" }
        };

        public Dictionary<int, string> ModelClasses => _modelClasses; // apparently this is better than making _modelClasses public

        public static event Action<Dictionary<int, string>>? ClassesUpdated;

        public static event Action<int>? ImageSizeUpdated;

        public static event Action<bool>? DynamicModelStatusChanged;

        private const int SAVE_FRAME_COOLDOWN_MS = 500;

        private Task _pendingSave = Task.CompletedTask;
        private DateTime lastSavedTime = DateTime.MinValue;
        private List<string>? _outputNames;

        private readonly RunOptions? _modeloptions;
        private InferenceSession? _onnxModel;
        private readonly string _modelPath;
        private bool _usingDirectML;
        private static readonly Fp16Notice NativeFp16Notice = new();
        private DirectMlGpuContext? _gpuContext;
        private bool _gpuCaptureDisabled;

        private Task? _aiLoopTask;
        private CancellationTokenSource? _aiLoopCancellation;
        private volatile bool _isAiLoopRunning;
        private volatile bool _benchmarkMode;
        private volatile bool _suppressOutputActions;
        private volatile bool _lastPredictionRanInference;
        private readonly SemaphoreSlim _inferenceGate = new(1, 1);
        private volatile bool _disposed;

        // Benchmarking
        private int _liveInferences;
        private int _zeroCopyGpuFrames;

        private int _liveSelections;
        private int _framesWithCandidates;
        private int _framesAwaitingMatch;
        private double _liveSeconds;
        private DetectedPlayerWindow? _visibleOverlay;
        private long _lastDisplayTimestamp;
        private bool _displayMissPending;

        public double AIConf = 0;

        // Tensor reuse (model inference)
        private FixedModelBuffers? _fixedModelBuffers;

        private float[]? _reusableFloatInput;
        private Float16[]? _reusableHalfInput;
        private bool _halfOutput;
        private List<NamedOnnxValue>? _reusableInputs;

        // Benchmarking
        private readonly ThreadLocal<Dictionary<string, BenchmarkData>> _benchmarks = new(() => new(), trackAllValues: true);


        private readonly CaptureManager _captureManager = new();
        private bool _trackingActive;
        private bool _observing;
        private int _releaseVersion;
        private readonly KalmanPrediction kalmanPrediction = new();
        private readonly ShalloePredictionV2 shalloePrediction = new();
        private readonly WiseTheFoxPrediction wtfpredictionManager = new();
        private string? _motionMethod;

        private readonly TriggerButton _trigger = new(MouseManager.GetMouseActions, ex => Log(LogLevel.Error, $"Trigger pulse failed: {ex.Message}"));

        private void ResetMotion()
        {
            MouseManager.ResetMovement();
            kalmanPrediction.Reset();
            wtfpredictionManager.Reset();
            shalloePrediction.Reset();
        }

        private readonly StickyAimSelector _stickyAimSelector = new();
        private PredictionFilter.FrameBuffer? _predictionBuffer;
        private readonly Func<RectangleF, Vector2> _aimPoint;
        private Vector2 _lastEffectiveCrosshair;
        private bool _lastUsedFollowDot;
        private bool _percentX, _percentY;
        private double _xPercent, _yPercent, _xOffset, _yOffset;
        private string _alignment = "";
        public Task<bool> InitializationTask { get; }
        public bool IsLoaded => _onnxModel != null && _outputNames != null;

        #endregion Variables


        public AIManager(string modelPath)
        {
            _modelPath = modelPath;
            _aimPoint = GetFrameAimPoint;

            // Initialize the cached image size
            _currentImageSize = AimSettings.ImageSize;

            _modeloptions = new RunOptions();

            // Attempt to load via DirectML (else fallback to CPU)
            InitializationTask = Task.Run(() => InitializeModel(modelPath));
        }


        #region AI

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ShouldPredict() =>
            AimProcessingDecisions.ShouldRunPrediction(
                AimSettings.ShowDetectedPlayer,
                AimSettings.ConstantAiTracking,
                InputBindingManager.IsHoldingBinding("Aim Keybind"),
                InputBindingManager.IsHoldingBinding("Second Aim Keybind"));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ShouldProcess() =>
            AimProcessingDecisions.ShouldProcessFrame(
                AimSettings.AimAssist,
                AimSettings.ShowDetectedPlayer,
                AimSettings.AutoTrigger);

        private async Task AiLoopAsync(CancellationToken cancellationToken)
        {
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
            }
            catch
            {
            }

            Stopwatch stopwatch = new();

            try
            {
                while (_isAiLoopRunning && !cancellationToken.IsCancellationRequested)
                {
                    bool sizeChangePending;
                    lock (_sizeLock)
                    {
                        sizeChangePending = _sizeChangePending;
                    }

                    if (_benchmarkMode)
                    {
                        _observing = false;
                        _trigger.Release();
                        HideDetection();
                        await Task.Delay(10, cancellationToken);
                        continue;
                    }

                    stopwatch.Restart();
                    long activeStart = 0;

                    try
                    {
                        if (sizeChangePending)
                        {
                            _trigger.Release();
                            HideDetection();
                            await Task.Delay(1, cancellationToken);
                            continue;
                        }

                        bool active = AimSettings.ConstantAiTracking ||
                            InputBindingManager.IsHoldingBinding("Aim Keybind") ||
                            InputBindingManager.IsHoldingBinding("Second Aim Keybind");
                        int release = InputBindingManager.AimReleaseVersion;
                        bool observing = ShouldProcess() && ShouldPredict();
                        if (active != _trackingActive || release != _releaseVersion || observing != _observing)
                        {
                            _trigger.Release();
                            _stickyAimSelector.Reset();
                            ResetMotion();
                            if (!active || !observing || release != _releaseVersion)
                                HideDetection();
                        }
                        _observing = observing;
                        _trackingActive = active;
                        _releaseVersion = release;

                        using (Benchmark("AILoopIteration"))
                        {
                            if (observing)
                            {
                                activeStart = Stopwatch.GetTimestamp();
                                Prediction? closestPrediction;
                                Prediction? displayDetection;
                                PointF? measured;
                                PointF observed;
                                using (Benchmark("CaptureToSelection"))
                                {
                                    // The performance helper can own the gate for an entire benchmark.
                                    // Release input before yielding a live frame to it.
                                    if (!_inferenceGate.Wait(0))
                                    {
                                        _trigger.Release();
                                        HideDetection();
                                        continue;
                                    }
                                    try
                                    {
                                        if (_benchmarkMode || _suppressOutputActions)
                                        {
                                            _trigger.Release();
                                            continue;
                                        }
                                        closestPrediction = DetectAndSelect(out displayDetection, out measured, out observed);
                                        if (!_lastPredictionRanInference && _stickyAimSelector.HasLock &&
                                            _stickyAimSelector.ExpireLock(Stopwatch.GetTimestamp(), AimSettings.StickyAimGraceMs))
                                            ResetMotion();
                                        if (_lastPredictionRanInference) _liveInferences++;
                                    }
                                    finally
                                    {
                                        _inferenceGate.Release();
                                    }
                                }

                                if (_suppressOutputActions || release != InputBindingManager.AimReleaseVersion)
                                {
                                    _trigger.Release();
                                    HideDetection();
                                    continue;
                                }

                                if (measured is PointF aim)
                                {
                                    using (Benchmark("HandleAim"))
                                    {
                                        HandleAim(aim, observed);
                                    }
                                }
                                else
                                {
                                    RcsCoordinator.Instance.NotifyAiTargetState(false, Stopwatch.GetTimestamp());
                                }

                                using (Benchmark("AutoTrigger"))
                                {
                                    UpdateTrigger(closestPrediction, cancellationToken);
                                }
                                if (displayDetection != null)
                                    UpdateDetectionOverlay(displayDetection, cancellationToken);
                                else if (_visibleOverlay != null)
                                {
                                    // A capture without a new frame is different from an inference miss.
                                    _displayMissPending |= _lastPredictionRanInference;
                                    if (Stopwatch.GetElapsedTime(_lastDisplayTimestamp).TotalMilliseconds >= DetectionHideDebounceMilliseconds &&
                                        (_displayMissPending || Stopwatch.GetElapsedTime(_captureManager.LastObservationTimestamp).TotalMilliseconds > 150))
                                        HideDetection();
                                }

                                if (closestPrediction == null)
                                {
                                    if (_lastPredictionRanInference && AimSettings.StickyAim && _stickyAimSelector.HasLock)
                                        MouseManager.PauseMovement(_captureManager.LastObservationTimestamp);
                                    continue;
                                }

                                AIConf = closestPrediction.Confidence;
                                _liveSelections++;
                            }
                            else
                            {
                                RcsCoordinator.Instance.NotifyAiTargetState(false, Stopwatch.GetTimestamp());
                                _trigger.Release();
                                HideDetection();
                                await Task.Delay(1, cancellationToken);
                            }
                        }
                    }
                    finally
                    {
                        stopwatch.Stop();
                        await ApplyFpsLimitAsync(stopwatch, cancellationToken);
                        if (activeStart != 0) _liveSeconds += Stopwatch.GetElapsedTime(activeStart).TotalSeconds;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _trigger.Release();
                Log(LogLevel.Error, $"AI loop stopped: {ex.Message}", true, 5000);
            }
            finally
            {
                _trigger.Release();
                HideDetection();
            }
        }

        private static async Task ApplyFpsLimitAsync(Stopwatch iterationStopwatch, CancellationToken cancellationToken)
        {
            int fpsLimit = AimSettings.AiFpsLimit;
            if (fpsLimit <= 0)
                return;

            double targetMilliseconds = 1000.0 / fpsLimit;
            double remainingMilliseconds = targetMilliseconds - iterationStopwatch.Elapsed.TotalMilliseconds;
            if (remainingMilliseconds > 1)
            {
                await Task.Delay((int)Math.Floor(remainingMilliseconds), cancellationToken);
            }
        }

        #region AI Loop Functions

        private void UpdateTrigger(Prediction? selected, CancellationToken token)
        {
            bool enabled = !_suppressOutputActions && _releaseVersion == InputBindingManager.AimReleaseVersion &&
                AimProcessingDecisions.ShouldAttemptAutoTrigger(AimSettings.AutoTrigger,
                    InputBindingManager.IsHoldingBinding("Aim Keybind"),
                    InputBindingManager.IsHoldingBinding("Second Aim Keybind"), AimSettings.ConstantAiTracking);
            if (!enabled)
            {
                _trigger.Release();
                return;
            }
            bool eligible = selected != null;
            if (eligible && AimSettings.CursorCheck)
            {
                eligible = _lastUsedFollowDot
                    ? selected!.ScreenBounds.Contains(_lastEffectiveCrosshair.X, _lastEffectiveCrosshair.Y)
                    : (WinAPICaller.TryGetCursorPosition(DisplayManager.CurrentDisplay?.Bounds ?? Rect.Empty, out var cursor) &&
                       selected!.ScreenBounds.Contains(cursor.X, cursor.Y));
            }

            _trigger.Update(eligible, AimSettings.SprayMode,
                eligible ? AimSettings.AutoTriggerDelayMilliseconds : 0, token);
        }

        private int _overlayUpdateInFlight;
        private int _overlayGeneration;

        private void HideDetection()
        {
            Interlocked.Increment(ref _overlayGeneration);
            _displayMissPending = false;
            var overlay = _visibleOverlay;
            if (overlay == null) return;
            _visibleOverlay = null;
            overlay.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () =>
            {
                overlay.DetectedPlayerFocus.Opacity = 0;
                overlay.DetectedPlayerConfidence.Opacity = 0;
                overlay.DetectedTracers.Opacity = 0;
            });
        }

        private void UpdateOverlay(DetectedPlayerWindow overlay, Prediction closestPrediction, CancellationToken cancellationToken)
        {
            int expectedGeneration = Volatile.Read(ref _overlayGeneration);
            if (Interlocked.CompareExchange(ref _overlayUpdateInFlight, 1, 0) != 0) return;
            var bounds = closestPrediction.ScreenBounds;
            var className = closestPrediction.ClassName;
            float confidence = closestPrediction.Confidence;
            overlay.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
            {
                try
                {
                    if (Volatile.Read(ref _overlayGeneration) != expectedGeneration || cancellationToken.IsCancellationRequested)
                        return;
                    var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(overlay);

                    var width = bounds.Width / dpi.DpiScaleX;
                    var height = bounds.Height / dpi.DpiScaleY;
                    var centerX = (bounds.X - DisplayManager.ScreenLeft) / dpi.DpiScaleX + width / 2;
                    var centerY = (bounds.Y - DisplayManager.ScreenTop) / dpi.DpiScaleY;

                    bool showConfidence = AimSettings.ShowAiConfidence;
                    overlay.DetectedPlayerConfidence.Opacity = showConfidence ? 1 : 0;
                    if (showConfidence)
                    {
                        overlay.DetectedPlayerConfidence.Content = $"{className}: {Math.Round(confidence * 100, 2)}%";

                        var labelEstimatedHalfWidth = overlay.DetectedPlayerConfidence.ActualWidth / 2.0;
                        overlay.DetectedPlayerConfidence.Margin = new Thickness(
                            centerX - labelEstimatedHalfWidth,
                            centerY - overlay.DetectedPlayerConfidence.ActualHeight - 2, 0, 0);
                    }
                    var showTracers = AimSettings.ShowTracers;
                    overlay.DetectedTracers.Opacity = showTracers ? 1 : 0;
                    if (showTracers)
                    {
                        var tracerPosition = AimSettings.TracerPosition;
                        overlay.DetectedTracers.X1 = DisplayManager.ScreenWidth / (2.0 * dpi.DpiScaleX);
                        overlay.DetectedTracers.Y1 = tracerPosition switch
                        {
                            "Top" => 0,
                            "Middle" => DisplayManager.ScreenHeight / (2.0 * dpi.DpiScaleY),
                            _ => DisplayManager.ScreenHeight / dpi.DpiScaleY
                        };

                        var boxTop = centerY;
                        var boxBottom = centerY + height;
                        var boxHorizontalCenter = centerX;
                        var boxVerticalCenter = centerY + (height / 2.0);
                        var boxLeft = centerX - (width / 2.0);
                        var boxRight = centerX + (width / 2.0);

                        switch (tracerPosition)
                        {
                            case "Top":
                                overlay.DetectedTracers.X2 = boxHorizontalCenter;
                                overlay.DetectedTracers.Y2 = boxTop;
                                break;

                            case "Bottom":
                                overlay.DetectedTracers.X2 = boxHorizontalCenter;
                                overlay.DetectedTracers.Y2 = boxBottom;
                                break;

                            case "Middle":
                                var screenHorizontalCenter = DisplayManager.ScreenWidth / (2.0 * dpi.DpiScaleX);
                                if (boxHorizontalCenter < screenHorizontalCenter)
                                {
                                    // if the box is on the left half of the screen, aim for the right-middle of the box
                                    overlay.DetectedTracers.X2 = boxRight;
                                    overlay.DetectedTracers.Y2 = boxVerticalCenter;
                                }
                                else
                                {
                                    // if the box is on the right half, aim for the left-middle
                                    overlay.DetectedTracers.X2 = boxLeft;
                                    overlay.DetectedTracers.Y2 = boxVerticalCenter;
                                }
                                break;

                            default:
                                // default to the bottom-center if the setting is unrecognized
                                overlay.DetectedTracers.X2 = boxHorizontalCenter;
                                overlay.DetectedTracers.Y2 = boxBottom;
                                break;
                        }
                    }

                    overlay.Opacity = AimSettings.OverlayOpacity;

                    overlay.DetectedPlayerFocus.Opacity = 1;
                    overlay.DetectedPlayerFocus.Margin = new Thickness(
                        centerX - (width / 2.0), centerY, 0, 0);
                    overlay.DetectedPlayerFocus.Width = width;
                    overlay.DetectedPlayerFocus.Height = height;
                }
                finally
                {
                    Interlocked.Exchange(ref _overlayUpdateInFlight, 0);
                }
            });
        }

        private void UpdateDetectionOverlay(Prediction closestPrediction, CancellationToken cancellationToken)
        {
            var overlay = AimSettings.ShowDetectedPlayer ? Dictionary.DetectedPlayerOverlay : null;
            if (overlay != _visibleOverlay) HideDetection();
            if (overlay != null)
            {
                using (Benchmark("UpdateOverlay"))
                {
                    UpdateOverlay(overlay, closestPrediction, cancellationToken);
                    _visibleOverlay = overlay;
                    _lastDisplayTimestamp = Stopwatch.GetTimestamp();
                    _displayMissPending = false;
                }
            }
        }

        private void HandleAim(PointF measured, PointF observed)
        {
            if (_suppressOutputActions || _releaseVersion != InputBindingManager.AimReleaseVersion)
            {
                RcsCoordinator.Instance.NotifyAiTargetState(false, Stopwatch.GetTimestamp());
                return;
            }

            if (AimSettings.AimAssist &&
                (AimSettings.ConstantAiTracking ||
                 AimSettings.AimAssist && InputBindingManager.IsHoldingBinding("Aim Keybind") ||
                 AimSettings.AimAssist && InputBindingManager.IsHoldingBinding("Second Aim Keybind")))
            {
                long time = _captureManager.LastObservationTimestamp;
                RcsCoordinator.Instance.NotifyAiTargetState(true, Stopwatch.GetTimestamp());
                string method = AimSettings.Predictions ? AimSettings.PredictionMethod : "";
                if (_motionMethod != method)
                    ResetMotion();
                _motionMethod = method;
                var correction = measured;
                if (method.Length != 0)
                {
                    using var predictionTiming = Benchmark(method);
                    correction = method switch
                    {
                        "Kalman Filter" => kalmanPrediction.Update(measured, time, AimSettings.KalmanLeadTime),
                        "Shall0e's Prediction" => shalloePrediction.Update(measured, time, AimSettings.ShalloeLeadMultiplier),
                        "wisethef0x's EMA Prediction" => wtfpredictionManager.Update(measured, time, AimSettings.WiseTheFoxLeadTime),
                        _ => measured
                    };
                }
                MouseManager.MoveCrosshair(correction.X, correction.Y, observed.X, observed.Y, time);
            }
            else
            {
                RcsCoordinator.Instance.NotifyAiTargetState(false, Stopwatch.GetTimestamp());
            }
        }

        private Vector2 GetFrameAimPoint(RectangleF bounds)
        {
            Vector2 basePoint = AimCoordinates.AimPoint(bounds,
                _percentX, _xPercent, _xOffset, _percentY, _yPercent, _yOffset, _alignment);

            if (!AimSettings.RcsAimWithFollowDot && AimSettings.RcsEnabled && AimSettings.RcsSmartSynergy)
                basePoint += RcsCoordinator.Instance.GetCurrentAimPointOffset();

            return basePoint;
        }

        internal static float DecodeConfidence(bool sticky, bool hadLock, float minConfidence, float rescueRatio)
        {
            rescueRatio = Math.Clamp(rescueRatio, .25f, 1f);
            return sticky && hadLock && rescueRatio < 1f ? minConfidence * rescueRatio : minConfidence;
        }

        private Prediction? DetectAndSelect(out Prediction? displayDetection, out PointF? measured, out PointF observed, bool useMousePosition = true)
        {
            displayDetection = null;
            measured = null;
            observed = default;
            if (_captureManager.HandlePendingDisplayChanges())
            {
                _stickyAimSelector.Reset();
                ResetMotion();
            }
            _lastPredictionRanInference = false;
            Vector2 followDotOffset = AimSettings.RcsAimWithFollowDot && RcsCoordinator.Instance.IsSpraying
                ? RcsCoordinator.Instance.GetFollowDotOffset(DisplayManager.ScreenHeight)
                : Vector2.Zero;
            var detectionBox = CreateDetectionBox(useMousePosition, followDotOffset, out var baseCenter);

            if (_onnxModel == null) return null;
            EnsureInferenceBuffers(_onnxModel);

            Bitmap? frame = null;
            Rectangle capturedBox = detectionBox;
            bool gpuFrame = false;
            using (Benchmark("ScreenGrab"))
            {
                if (AimSettings.ScreenCaptureMethod == "DirectX" && !_benchmarkMode && !AimSettings.CollectDataWhilePlaying)
                {
                    if (!_gpuCaptureDisabled && _gpuContext != null && _fixedModelBuffers?.HasGpuInput == true)
                    {
                        gpuFrame = _captureManager.TryCaptureToGpu(detectionBox, IMAGE_SIZE, _gpuContext,
                            _reusableHalfInput != null, out capturedBox);
                        if (!gpuFrame)
                        {
                            if (_captureManager.GpuCaptureFailure is not { } reason) return null;
                            DisableGpuCapture(reason);
                        }
                    }
                    if (!gpuFrame)
                    {
                        bool captured = _reusableHalfInput != null
                            ? _captureManager.TryCaptureToTensor(detectionBox, _reusableHalfInput, IMAGE_SIZE, out capturedBox)
                            : _captureManager.TryCaptureToTensor(detectionBox, _reusableFloatInput!, IMAGE_SIZE, out capturedBox);
                        if (!captured) return null;
                    }
                }
                else
                {
                    frame = _captureManager.BorrowFrame(detectionBox, out capturedBox, allowStaleCache: _benchmarkMode);
                    if (frame == null) return null;
                }
            }
            detectionBox = capturedBox;

            IDisposableReadOnlyCollection<DisposableNamedOnnxValue>? results = null;
            TensorBase? outputTensor = null;

            try
            {
                if (frame != null)
                {
                    using var timing = Benchmark(_reusableHalfInput != null ? "BitmapToHalfArray" : "BitmapToFloatArray");
                    if (_reusableHalfInput != null) BitmapToHalfArrayInPlace(frame, _reusableHalfInput, IMAGE_SIZE);
                    else BitmapToFloatArrayInPlace(frame, _reusableFloatInput!, IMAGE_SIZE);
                }

                using (Benchmark("ModelInference"))
                {
                    if (_fixedModelBuffers != null)
                    {
                        try { outputTensor = _fixedModelBuffers.Run(_onnxModel, _modeloptions!, gpuFrame); }
                        catch (Exception ex) when (gpuFrame)
                        {
                            DisableGpuCapture(ex.Message);
                            return null;
                        }
                        if (gpuFrame) _zeroCopyGpuFrames++;
                    }
                    else
                    {
                        results = _onnxModel.Run(_reusableInputs, _outputNames, _modeloptions);
                        outputTensor = _halfOutput ? results[0].AsTensor<Float16>() : results[0].AsTensor<float>();
                    }
                    _lastPredictionRanInference = true;
                }

                if (outputTensor == null)
                {
                    Log(LogLevel.Error, "Model inference returned null output tensor.", true, 2000);
                    return null;
                }

                bool sticky = AimSettings.StickyAim && _trackingActive;
                float fovSize = Math.Clamp((float)AimSettings.FovSize, 0, IMAGE_SIZE);
                float stickyThreshold = (float)AimSettings.StickyAimThreshold;
                if (sticky && !_benchmarkMode && _stickyAimSelector.ExpireLock(_captureManager.LastObservationTimestamp, AimSettings.StickyAimGraceMs))
                    ResetMotion();
                bool hadLock = _stickyAimSelector.HasLock;

                //redundant, but i might need later not sure
                //float inset = sticky && hadLock ? 0 : (IMAGE_SIZE - fovSize) / 2;
                float inset = 0;
                var crosshair = baseCenter + followDotOffset;
                _lastEffectiveCrosshair = crosshair;
                _lastUsedFollowDot = followDotOffset != Vector2.Zero;

                _percentX = AimSettings.UseXAxisPercentageAdjustment;
                _percentY = AimSettings.UseYAxisPercentageAdjustment;
                _xPercent = AimSettings.XOffsetPercent;
                _yPercent = AimSettings.YOffsetPercent;
                _xOffset = AimSettings.XOffset;
                _yOffset = AimSettings.YOffset;
                _alignment = AimSettings.AimingBoundariesAlignment;

                float minConfidence = AimSettings.MinimumConfidence;
                float decodeFloor = DecodeConfidence(sticky, hadLock, minConfidence, (float)AimSettings.StickyRescueFloorRatio);
                List<Prediction> predictions;
                using (Benchmark("DecodeDetections"))
                {
                    string selectedClass = AimSettings.TargetClass;

                    predictions = PredictionFilter.CreatePredictions(
                        outputTensor,
                        detectionBox,
                        IMAGE_SIZE,
                        NUM_DETECTIONS,
                        NUM_CLASSES,
                        _modelClasses,
                        decodeFloor,
                        selectedClass,
                        inset,
                        IMAGE_SIZE - inset,
                        inset,
                        IMAGE_SIZE - inset,
                        capturedPixels: _captureManager.CapturedPixels,
                        nmsIouThreshold: (float)AimSettings.NmsIouThreshold, buffer: _predictionBuffer);
                }

                if (_benchmarkMode)
                {
                    return StickyAimSelector.NearestToCenter(predictions, crosshair, _aimPoint, fovSize, minConfidence);
                }

                Prediction? finalTarget;
                using (Benchmark("SelectTarget"))
                {
                    finalTarget = _stickyAimSelector.SelectTarget(
                        sticky, stickyThreshold, predictions,
                        _captureManager.LastObservationTimestamp, crosshair, _aimPoint,
                        AimSettings.StickyAimGraceMs, detectionBox, fovSize, minConfidence, (float)AimSettings.StickyMaxMatchCost);
                    displayDetection = AimSettings.ShowDetectedPlayer
                        ? _stickyAimSelector.ForDisplay(finalTarget, predictions, crosshair, _aimPoint, fovSize, minConfidence) : null;
                }
                if (predictions.Count != 0)
                {
                    _framesWithCandidates++;
                    if (finalTarget == null) _framesAwaitingMatch++;
                }
                if (frame != null) SaveFrame(frame, outputTensor, detectionBox);
                if (_stickyAimSelector.Acquired || (hadLock && !_stickyAimSelector.HasLock)) ResetMotion();
                if (finalTarget != null && AimSettings.AimAssist)
                {
                    using var timing = Benchmark("CalculateCoordinates");
                    var error = _aimPoint(finalTarget.ScreenBounds) - crosshair;
                    observed = new PointF(error.X, error.Y);
                    if (sticky && _stickyAimSelector.ObservedLockCenter() is Vector2 center)
                        error += center - new Vector2(finalTarget.ScreenCenterX, finalTarget.ScreenCenterY);
                    measured = new PointF(error.X, error.Y);
                }
                return finalTarget;
            }
            finally
            {
                results?.Dispose();
            }
        }

        private Rectangle CreateDetectionBox(bool useMousePosition, Vector2 followDotOffset, out Vector2 baseCenter)
        {
            string detectionAreaType = AimSettings.DetectionAreaType;
            System.Drawing.Point mousePosition = default;
            bool mouseOnCurrentDisplay = false;

            if (useMousePosition && detectionAreaType == "Closest to Mouse")
            {
                mouseOnCurrentDisplay = WinAPICaller.TryGetCursorPosition(DisplayManager.CurrentDisplay?.Bounds ?? Rect.Empty, out mousePosition);
            }

            var displayBounds = new Rectangle(
                DisplayManager.ScreenLeft,
                DisplayManager.ScreenTop,
                DisplayManager.ScreenWidth,
                DisplayManager.ScreenHeight);

            var box = CaptureTargetSelector.SelectDetectionBox(
                detectionAreaType,
                IMAGE_SIZE,
                displayBounds,
                mousePosition,
                mouseOnCurrentDisplay);

            baseCenter = new Vector2(box.Left + box.Width / 2f, box.Top + box.Height / 2f);

            if (detectionAreaType != "Closest to Mouse" &&
                AimSettings.RcsAimWithFollowDot &&
                AimSettings.RcsCropFollowDot &&
                followDotOffset != Vector2.Zero)
            {
                int half = IMAGE_SIZE / 2;
                int minCenterX = displayBounds.Left + half;
                int maxCenterX = Math.Max(minCenterX, displayBounds.Right - half);
                int minCenterY = displayBounds.Top + half;
                int maxCenterY = Math.Max(minCenterY, displayBounds.Bottom - half);

                int shiftedX = Math.Clamp((int)MathF.Round(baseCenter.X + followDotOffset.X), minCenterX, maxCenterX);
                int shiftedY = Math.Clamp((int)MathF.Round(baseCenter.Y + followDotOffset.Y), minCenterY, maxCenterY);
                return new Rectangle(shiftedX - half, shiftedY - half, IMAGE_SIZE, IMAGE_SIZE);
            }

            return box;
        }


        #endregion AI Loop Functions

        #endregion AI

        #region Screen Capture

        private void SaveFrame(Bitmap frame, TensorBase output, Rectangle crop)
        {
            bool label = AimSettings.AutoLabelData;
            if (_suppressOutputActions || !AimSettings.CollectDataWhilePlaying ||
                (AimSettings.ConstantAiTracking && !label) || !_pendingSave.IsCompleted ||
                (DateTime.UtcNow - lastSavedTime).TotalMilliseconds < SAVE_FRAME_COOLDOWN_MS) return;

            var boxes = label ? PredictionFilter.CreatePredictions(output, crop, IMAGE_SIZE,
                NUM_DETECTIONS, NUM_CLASSES, _modelClasses, AimSettings.MinimumConfidence,
                "Best Confidence", 0, IMAGE_SIZE, 0, IMAGE_SIZE, clipToBounds: true, capturedPixels: _captureManager.CapturedPixels,
                nmsIouThreshold: (float)AimSettings.NmsIouThreshold) : null;
            var ownedFrame = (Bitmap)frame.Clone();
            lastSavedTime = DateTime.UtcNow;
            _pendingSave = Task.Run(() =>
            {
                using (ownedFrame)
                {
                    string id = Guid.NewGuid().ToString();
                    string imagePath = Path.Combine("bin", "images", id + ".jpg");
                    string labelPath = Path.Combine("bin", "labels", id + ".txt");
                    try
                    {
                        if (boxes != null)
                            TrainingLabels.Write(labelPath, boxes, ownedFrame.Width, ownedFrame.Height);
                        ownedFrame.Save(imagePath, ImageFormat.Jpeg);
                    }
                    catch (Exception ex)
                    {
                        Log(LogLevel.Error, $"Frame export {id} failed: {ex.Message}");
                        try { File.Delete(imagePath); File.Delete(labelPath); }
                        catch (Exception cleanup) { Log(LogLevel.Warning, cleanup.Message); }
                    }
                }
            });
        }

        #endregion Screen Capture

        private void StopAiLoop()
        {
            _isAiLoopRunning = false;
            _aiLoopCancellation?.Cancel();
            try { _trigger.Release(); }
            catch (Exception ex) { Log(LogLevel.Error, $"Trigger release failed during shutdown: {ex.Message}"); }

            try
            {
                Task? loopTask = _aiLoopTask;
                if (loopTask != null && !loopTask.Wait(TimeSpan.FromSeconds(5)))
                {
                    Log(LogLevel.Warning, "AI loop is still stopping; waiting before disposing model resources.");
                    loopTask.Wait();
                }
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(inner => inner is OperationCanceledException))
            {
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warning, $"AI loop did not stop cleanly: {ex.Message}");
            }
            finally
            {
                _aiLoopCancellation?.Dispose();
                _aiLoopCancellation = null;
                _aiLoopTask = null;
            }
        }

        public void Dispose()
        {
            lock (_sizeLock)
            {
                if (_disposed) return;
                _disposed = true;
                _sizeChangePending = true;
            }

            // Loading can still be notifying WPF synchronously. Let that worker finish
            // before tearing down resources, without blocking its dispatcher callbacks.
            if (!InitializationTask.IsCompleted)
            {
                _ = InitializationTask.ContinueWith(_ => DisposeResources(), CancellationToken.None,
                    TaskContinuationOptions.None, TaskScheduler.Default);
                return;
            }
            DisposeResources();
        }

        private void DisposeResources()
        {
            StopAiLoop();
            _pendingSave.GetAwaiter().GetResult();
            // A canceled benchmark restores its original session before releasing this gate.
            _inferenceGate.Wait();
            try
            {
                PrintBenchmarks();
                _benchmarks.Dispose();
                _captureManager.Dispose();
                DisposeLoadedModel();
            }
            finally
            {
                _modeloptions?.Dispose();
                _inferenceGate.Dispose();
            }
        }
    }
}
