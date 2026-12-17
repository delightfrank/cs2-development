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
        #region Models

        private async Task<bool> InitializeModel(string modelPath)
        {
            using (Benchmark("ModelInitialization"))
            {
                try
                {
                    return await LoadModelAsync(modelPath, useDirectML: true);
                }
                catch (Exception ex)
                {
                    Log(LogLevel.Error, $"Error starting the model via DirectML: {ex.Message}\n\nFalling back to CPU, performance may be poor.", true);

                    try
                    {
                        return await LoadModelAsync(modelPath, useDirectML: false);
                    }
                    catch (Exception e)
                    {
                        Log(LogLevel.Error, $"Error starting the model via CPU: {e.Message}, you won't be able to aim assist at all.", true);
                        return false;
                    }
                }
            }
        }

        private Task<bool> LoadModelAsync(string modelPath, bool useDirectML)
        {
            try
            {
                if (useDirectML && AimSettings.ScreenCaptureMethod == "DirectX")
                {
                    try { _gpuContext = DirectMlGpuContext.Create(); }
                    catch (Exception ex) { DisableGpuCapture(ex.Message); }
                }
                OnnxModelLoadResult loadedModel;
                try { loadedModel = OnnxModelSessionFactory.Load(modelPath, useDirectML, _gpuContext, IMAGE_SIZE); }
                catch (Exception ex) when (_gpuContext != null)
                {
                    DisableGpuCapture(ex.Message);
                    _gpuContext.Dispose();
                    _gpuContext = null;
                    loadedModel = OnnxModelSessionFactory.Load(modelPath, useDirectML, imageSize: IMAGE_SIZE);
                }
                _onnxModel = loadedModel.Session;
                _sourceInputs = loadedModel.SourceInputs;
                _usingDirectML = useDirectML;
                _outputNames = loadedModel.OutputNames;

                // Validate the onnx model output shape (ensure model is OnnxV8)
                if (!ValidateOnnxShape(loadedModel.SourceInputs))
                {
                    DisposeLoadedModel();
                    return Task.FromResult(false);
                }
                EnsureInferenceBuffers(_onnxModel);
            }
            catch
            {
                DisposeLoadedModel();
                throw;
            }

            // This method runs on the model-loading worker, before the live loop owns these resources.
            try
            {
                using (Benchmark("ModelWarmup"))
                {
                    for (int i = 0; i < 2; i++)
                    {
                        if (_fixedModelBuffers != null)
                            _fixedModelBuffers.Run(_onnxModel, _modeloptions!);
                        else
                        {
                            using var outputs = _onnxModel.Run(_reusableInputs, _outputNames, _modeloptions);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warning, $"Model warmup failed: {ex.Message}");
            }

            try
            {
                using (Benchmark("CapturePreparation"))
                {
                    if (_fixedModelBuffers?.HasGpuInput == true && AimSettings.ScreenCaptureMethod == "DirectX")
                        _captureManager.InitializeDxgiDuplication();
                    else _captureManager.PrepareDirectX(IMAGE_SIZE);
                }
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warning, $"DirectX preparation deferred to first capture: {ex.Message}");
            }

            if (_disposed) return Task.FromResult(false);
            if (NativeFp16Notice.ShouldWarn(_usingDirectML, _reusableHalfInput != null,
                _gpuContext == null ? null : (_gpuContext.AdapterLuid,
                    _gpuContext.NativeFp16Known ? _gpuContext.SupportsNativeFp16 : null),
                DirectMlGpuContext.QueryDefaultInferenceAdapter))
            {
                try { Log(LogLevel.Warning, "This GPU lacks native FP16 shader operations. An FP32 model may run faster on this system.", true, 6000); }
                catch (Exception ex) { Debug.WriteLine($"FP16 notification failed: {ex.Message}"); }
            }
            _isAiLoopRunning = true;
            _aiLoopCancellation?.Dispose();
            _aiLoopCancellation = new CancellationTokenSource();
            CancellationToken loopCancellation = _aiLoopCancellation.Token;
            _aiLoopTask = Task.Factory.StartNew(
                () => AiLoopAsync(loopCancellation),
                loopCancellation,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default).Unwrap();
            return Task.FromResult(true);
        }

        private void DisposeLoadedModel()
        {
            try { _gpuContext?.Drain(); }
            finally
            {
                ReleaseInferenceBuffers();
                _onnxModel?.Dispose();
                _onnxModel = null;
                _gpuContext?.Dispose();
                _gpuContext = null;
                _outputNames = null;
            }
        }

        private void DisableGpuCapture(string reason)
        {
            if (_gpuCaptureDisabled) return;
            _gpuCaptureDisabled = true;
            Log(LogLevel.Warning, $"Zero-copy capture unavailable. Using CPU staging for this session: {reason}");
        }

        private bool ValidateOnnxShape(IReadOnlyDictionary<string, NodeMetadata> inputMetadata)
        {
            if (_onnxModel != null)
            {
                var outputMetadata = _onnxModel.OutputMetadata;

                Log(LogLevel.Info, "=== Model Metadata ===");
                Log(LogLevel.Info, "Input Metadata:");

                bool isDynamic = false;
                int fixedInputSize = 0;

                foreach (var kvp in inputMetadata)
                {
                    string dimensionsStr = string.Join("x", kvp.Value.Dimensions);
                    Log(LogLevel.Info, $"  Name: {kvp.Key}, Dimensions: {dimensionsStr}");

                    // Check if model is dynamic (dimensions are -1)
                    if (kvp.Value.Dimensions.Any(d => d == -1))
                    {
                        isDynamic = true;
                    }
                    else if (kvp.Value.Dimensions.Length == 4)
                    {
                        // For fixed models, check if it's the expected format (1x3xHxW)
                        fixedInputSize = kvp.Value.Dimensions[2]; // Height should equal Width for square models
                    }
                }

                Log(LogLevel.Info, "Output Metadata:");
                foreach (var kvp in outputMetadata)
                {
                    string dimensionsStr = string.Join("x", kvp.Value.Dimensions);
                    Log(LogLevel.Info, $"  Name: {kvp.Key}, Dimensions: {dimensionsStr}");
                }

                IsDynamicModel = isDynamic;
                CurrentModelIsDynamic = isDynamic;

                if (IsDynamicModel)
                {
                    // For dynamic models, calculate NUM_DETECTIONS based on selected image size
                    NUM_DETECTIONS = CalculateNumDetections(IMAGE_SIZE);
                    LoadClasses();
                    ImageSizeUpdated?.Invoke(IMAGE_SIZE);
                    Log(LogLevel.Info, $"Loaded dynamic model - using selected image size {IMAGE_SIZE}x{IMAGE_SIZE} with {NUM_DETECTIONS} detections", true, 3000);
                }
                else
                {
                    // For fixed models, auto-adjust image size if needed
                    ModelFixedSize = fixedInputSize;

                    // List of supported sizes
                    var supportedSizes = new[] { "640", "512", "416", "320", "256", "160" };
                    var fixedSizeStr = fixedInputSize.ToString();

                    if (!supportedSizes.Contains(fixedSizeStr))
                    {
                        Log(LogLevel.Error,
                            $"Model requires unsupported size {fixedInputSize}x{fixedInputSize}. Supported sizes are: {string.Join(", ", supportedSizes)}",
                            true, 10000);
                        return false;
                    }

                    // Always calculate NUM_DETECTIONS based on the model's fixed size
                    NUM_DETECTIONS = CalculateNumDetections(fixedInputSize);
                    _currentImageSize = fixedInputSize;

                    if (fixedInputSize != AimSettings.ImageSize)
                    {
                        // Auto-adjust the image size to match the model
                        Log(LogLevel.Warning,
                            $"Fixed-size model expects {fixedInputSize}x{fixedInputSize}. Automatically adjusting Image Size setting.",
                            true, 3000);

                        AimSettings.ImageSize = fixedInputSize;

                        // Update the UI dropdown if it exists
                        Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            try
                            {
                                // Find the MainWindow and update the dropdown
                                var mainWindow = Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
                                if (mainWindow?.SettingsMenuControlInstance != null)
                                {
                                    mainWindow.SettingsMenuControlInstance.UpdateImageSizeDropdown(fixedSizeStr);
                                }
                            }
                            catch { }
                        });
                    }

                    ImageSizeUpdated?.Invoke(fixedInputSize);
                    LoadClasses();

                    // For static models, validate the expected shape
                    var expectedShape = new int[] { 1, 4 + NUM_CLASSES, NUM_DETECTIONS };
                    if (!outputMetadata.Values.All(metadata => metadata.Dimensions.SequenceEqual(expectedShape)))
                    {
                        Log(LogLevel.Error,
                            $"Output shape does not match the expected shape of {string.Join("x", expectedShape)}.\nThis model will not work with Aimmy, please use an YOLOv8 model converted to ONNXv8.",
                            true, 10000);
                        return false;
                    }

                    Log(LogLevel.Info, $"Loaded fixed-size model: {fixedInputSize}x{fixedInputSize}", true, 2000);
                }

                // Notify UI about dynamic model status
                DynamicModelStatusChanged?.Invoke(IsDynamicModel);

                return true;
            }

            return false;
        }

        private void LoadClasses()
        {
            if (_onnxModel == null) return;
            _modelClasses.Clear();

            try
            {
                var metadata = _onnxModel.ModelMetadata;

                if (metadata != null &&
                    metadata.CustomMetadataMap.TryGetValue("names", out string? value) &&
                    !string.IsNullOrEmpty(value))
                {
                    JObject data = JObject.Parse(value);
                    if (data != null && data.Type == JTokenType.Object)
                    {
                        //int maxClassId = -1;
                        foreach (var item in data)
                        {
                            if (int.TryParse(item.Key, out int classId) && item.Value != null && item.Value.Type == JTokenType.String)
                            {
                                _modelClasses[classId] = item.Value.ToString();
                            }
                        }
                        NUM_CLASSES = _modelClasses.Count > 0 ? _modelClasses.Keys.Max() + 1 : 1;
                        Log(LogLevel.Info, $"Loaded {_modelClasses.Count} class(es) from model metadata: {data.ToString(Newtonsoft.Json.Formatting.None)}", false);
                    }
                    else
                    {
                        Log(LogLevel.Error, "Model metadata 'names' field is not a valid JSON object.", true);
                    }
                }
                else
                {
                    Log(LogLevel.Error, "Model metadata does not contain 'names' field for classes.", true);
                }
                ClassesUpdated?.Invoke(new Dictionary<int, string>(_modelClasses));
            }
            catch (Exception ex)
            {
                Log(LogLevel.Error, $"Error loading classes: {ex.Message}", true);
            }
        }

        #endregion Models

        private void EnsureInferenceBuffers(InferenceSession session)
        {
            int length = checked(3 * IMAGE_SIZE * IMAGE_SIZE);
            if ((_reusableFloatInput?.Length ?? _reusableHalfInput?.Length) == length) return;

            ReleaseInferenceBuffers();
            var input = session.InputMetadata.First();
            _predictionBuffer = new PredictionFilter.FrameBuffer(NUM_DETECTIONS, NUM_CLASSES, _modelClasses);
            Type inputType = input.Value.ElementType;
            Type outputType = session.OutputMetadata.First().Value.ElementType;
            _halfOutput = outputType == typeof(Float16);
            if (!_halfOutput && outputType != typeof(float))
                throw new NotSupportedException($"Unsupported model output type {outputType.Name}.");

            if (inputType == typeof(Float16)) _reusableHalfInput = Bind(new Float16[length]);
            else if (inputType == typeof(float)) _reusableFloatInput = Bind(new float[length]);
            else throw new NotSupportedException($"Unsupported model input type {inputType.Name}.");

            Log(LogLevel.Info, $"Model precision: Input={(_reusableHalfInput != null ? "Float16" : "Float32")}, Output={(_halfOutput ? "Float16" : "Float32")}");

            T[] Bind<T>(T[] buffer) where T : unmanaged
            {
                if (_usingDirectML)
                    _fixedModelBuffers = FixedModelBuffers.TryCreate(session, IMAGE_SIZE, buffer, [1, 4 + NUM_CLASSES, NUM_DETECTIONS]);
                if (_fixedModelBuffers != null && _gpuContext != null && !_gpuCaptureDisabled && !_benchmarkMode)
                {
                    try { _fixedModelBuffers.BindGpuInput(_gpuContext.GetInputTensor(IMAGE_SIZE, typeof(T) == typeof(Float16))); }
                    catch (Exception ex) { DisableGpuCapture(ex.Message); }
                }
                if (_fixedModelBuffers == null)
                {
                    var tensor = new DenseTensor<T>(buffer, new[] { 1, 3, IMAGE_SIZE, IMAGE_SIZE });
                    _reusableInputs = [NamedOnnxValue.CreateFromTensor(input.Key, tensor)];
                }
                return buffer;
            }
        }

        private void ReleaseInferenceBuffers()
        {
            _fixedModelBuffers?.Dispose();
            _fixedModelBuffers = null;
            _reusableFloatInput = null;
            _reusableHalfInput = null;
            _reusableInputs = null;
            _predictionBuffer = null;
        }
    }
}
