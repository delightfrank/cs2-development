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
        #region Benchmarking

        private class BenchmarkData
        {
            public double TotalTime { get; set; }
            public int CallCount { get; set; }
            public double MinTime { get; set; } = double.MaxValue;
            public double MaxTime { get; set; }
            public long OverFrameBudget { get; set; }
            public double AverageTime => CallCount > 0 ? (double)TotalTime / CallCount : 0;
        }

        private BenchmarkScope Benchmark(string name) => new(this, name);

        private readonly struct BenchmarkScope(AIManager manager, string name) : IDisposable
        {
            private readonly long _start = Stopwatch.GetTimestamp();

            public void Dispose() => manager.RecordBenchmark(name, Stopwatch.GetElapsedTime(_start).TotalMilliseconds);
        }

        private void RecordBenchmark(string name, double elapsedMs)
        {
            var benchmarks = _benchmarks.Value!;
            if (!benchmarks.TryGetValue(name, out var data))
            {
                data = new BenchmarkData();
                benchmarks[name] = data;
            }

            data.TotalTime += elapsedMs;
            data.CallCount++;
            if (elapsedMs > 1000.0 / 60) data.OverFrameBudget++;
            data.MinTime = Math.Min(data.MinTime, elapsedMs);
            data.MaxTime = Math.Max(data.MaxTime, elapsedMs);
        }

        private void PrintBenchmarks()
        {
            // DisposeResources has joined the live loop and acquired the inference gate.
            var totals = new Dictionary<string, BenchmarkData>();
            foreach (var writer in _benchmarks.Values)
            foreach (var (name, sample) in writer)
            {
                if (!totals.TryGetValue(name, out var sum)) totals[name] = sum = new();
                sum.TotalTime += sample.TotalTime;
                sum.CallCount += sample.CallCount;
                sum.OverFrameBudget += sample.OverFrameBudget;
                sum.MinTime = Math.Min(sum.MinTime, sample.MinTime);
                sum.MaxTime = Math.Max(sum.MaxTime, sample.MaxTime);
            }
            var lines = new List<string>
            {
                "=== AIManager Performance Benchmarks ==="
            };

            foreach (var kvp in totals.OrderBy(x => x.Key))
            {
                var data = kvp.Value;
                lines.Add($"{kvp.Key}: Avg={data.AverageTime:F2}ms, Min={data.MinTime:F2}ms, Max={data.MaxTime:F2}ms, Count={data.CallCount}, >16.7ms={data.OverFrameBudget}");
            }

            if (_captureManager.SlowestReadback is { } readback) lines.Add(readback);
            lines.Add(_captureManager.ReadbackCounts);
            lines.Add($"Zero-copy GPU frames: {_zeroCopyGpuFrames}/{_liveInferences}");
            lines.Add($"Frames with eligible detections: {_framesWithCandidates}/{_liveInferences}, with detections but no sticky match: {_framesAwaitingMatch}");
            lines.Add($"Active inference FPS: {(_liveSeconds > 0 ? _liveInferences / _liveSeconds : 0):F2}, selected frames: {_liveSelections}/{_liveInferences}");

            Log(LogLevel.Info, string.Join(Environment.NewLine, lines));
        }

        #endregion Benchmarking

        public async Task<PerformanceBenchmarkReport> RunPerformanceBenchmarkAsync(
            IProgress<PerformanceBenchmarkProgress>? progress = null,
            CancellationToken cancellationToken = default,
            PerformanceGoal goal = PerformanceGoal.Balanced)
        {
            CancellationTokenSource benchmarkCancellation;
            bool originalSizeChangePending;
            lock (_sizeLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (!IsLoaded || _aiLoopCancellation == null)
                    throw new InvalidOperationException("Load a model before running the performance helper.");
                if (_benchmarkMode) throw new InvalidOperationException("A performance benchmark is already running.");
                benchmarkCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _aiLoopCancellation.Token);
                originalSizeChangePending = _sizeChangePending;
                _sizeChangePending = false;
                _benchmarkMode = true;
                _suppressOutputActions = true;
            }
            using var ownedCancellation = benchmarkCancellation;
            cancellationToken = benchmarkCancellation.Token;

            int originalImageSize = IMAGE_SIZE;
            int originalDetections = NUM_DETECTIONS;
            InferenceSession? originalSession = _onnxModel;
            List<string>? originalOutputNames = _outputNames;
            bool originalUsingDirectML = _usingDirectML;

            int[] supportedSizes = [640, 512, 416, 320, 256, 160];
            int[] sizes = IsDynamicModel
                ? supportedSizes
                    .OrderBy(size => size == originalImageSize ? 0 : 1)
                    .ThenByDescending(size => size)
                    .ToArray()
                : [ModelFixedSize];

            var results = new List<PerformanceBenchmarkSizeResult>(sizes.Length);
            bool gateEntered = false;
            Exception? benchmarkException = null;
            Exception? restoreException = null;

            try
            {
                await Task.Delay(80, cancellationToken).ConfigureAwait(false);
                await _inferenceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                gateEntered = true;
                _stickyAimSelector.Reset();

                for (int i = 0; i < sizes.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int size = sizes[i];

                    progress?.Report(new PerformanceBenchmarkProgress(
                        i + 1,
                        sizes.Length,
                        size,
                        $"Preparing {size}px model"));

                    ConfigureBenchmarkImageSize(size);
                    if (i > 0 || size != originalImageSize)
                    {
                        ReloadBenchmarkModelSession(originalSession);
                    }

                    progress?.Report(new PerformanceBenchmarkProgress(
                        i + 1,
                        sizes.Length,
                        size,
                        $"Warming up {size}px"));

                    await RunBenchmarkWarmupAsync(
                        cancellationToken,
                        progress,
                        i + 1,
                        sizes.Length,
                        size);

                    progress?.Report(new PerformanceBenchmarkProgress(
                        i + 1,
                        sizes.Length,
                        size,
                        $"Testing {size}px"));

                    PerformanceBenchmarkSizeResult result = await RunBenchmarkSampleAsync(
                        BenchmarkSampleDuration,
                        true,
                        cancellationToken,
                        progress,
                        i + 1,
                        sizes.Length,
                        size,
                        "Testing");

                    results.Add(result);
                }
            }
            catch (Exception ex)
            {
                benchmarkException = ex;
            }
            finally
            {
                try
                {
                    if (gateEntered)
                    {
                        RestoreBenchmarkState(
                            originalImageSize,
                            originalDetections,
                            originalSession,
                            originalOutputNames,
                            originalUsingDirectML);
                    }
                }
                catch (Exception ex)
                {
                    restoreException = ex;
                    Log(LogLevel.Error, $"Performance helper could not restore the model session: {ex.Message}", true, 5000);
                }
                finally
                {
                    if (gateEntered)
                    {
                        _stickyAimSelector.Reset();
                        _inferenceGate.Release();
                    }

                    lock (_sizeLock)
                    {
                        _sizeChangePending = _sizeChangePending || originalSizeChangePending;
                        _suppressOutputActions = false;
                        _benchmarkMode = false;
                    }
                }
            }

            ThrowIfBenchmarkFailed(benchmarkException, restoreException);

            var recommendations = PerformanceRecommendationBuilder.BuildChoices(
                results,
                originalImageSize,
                !IsDynamicModel,
                goal);
            var recommendation = recommendations.Primary;

            progress?.Report(new PerformanceBenchmarkProgress(
                sizes.Length,
                sizes.Length,
                recommendation.SuggestedImageSize,
                "Complete"));

            return new PerformanceBenchmarkReport(results, recommendation, !IsDynamicModel, recommendations, goal);
        }

        private static void ThrowIfBenchmarkFailed(Exception? benchmarkException, Exception? restoreException)
        {
            if (restoreException != null)
            {
                throw new InvalidOperationException(
                    "Performance helper could not restore the model session. Reload the model before applying settings.",
                    restoreException);
            }

            if (benchmarkException != null)
            {
                ExceptionDispatchInfo.Capture(benchmarkException).Throw();
            }
        }

        private async Task RunBenchmarkWarmupAsync(
            CancellationToken cancellationToken,
            IProgress<PerformanceBenchmarkProgress>? progress,
            int stepIndex,
            int totalSteps,
            int imageSize)
        {
            var warmupStopwatch = Stopwatch.StartNew();
            var progressStopwatch = Stopwatch.StartNew();
            var recentFrameTimes = new Queue<double>(BenchmarkStabilityWindow);
            int inferenceCount = 0;

            while (warmupStopwatch.Elapsed < BenchmarkWarmupMaximumDuration)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var frameStopwatch = Stopwatch.StartNew();
                DetectAndSelect(out _, out _, out _, useMousePosition: false);
                frameStopwatch.Stop();

                if (_lastPredictionRanInference)
                {
                    inferenceCount++;
                    recentFrameTimes.Enqueue(frameStopwatch.Elapsed.TotalMilliseconds);
                    if (recentFrameTimes.Count > BenchmarkStabilityWindow)
                    {
                        recentFrameTimes.Dequeue();
                    }
                }

                if (progress != null && progressStopwatch.ElapsedMilliseconds >= 250)
                {
                    double requiredProgress = Math.Min(
                        warmupStopwatch.Elapsed.TotalMilliseconds / BenchmarkWarmupMinimumDuration.TotalMilliseconds,
                        inferenceCount / (double)BenchmarkWarmupMinimumInferences);
                    double maxProgress = warmupStopwatch.Elapsed.TotalMilliseconds / BenchmarkWarmupMaximumDuration.TotalMilliseconds;
                    int secondsLeft = Math.Max(0, (int)Math.Ceiling((BenchmarkWarmupMinimumDuration - warmupStopwatch.Elapsed).TotalSeconds));

                    progress.Report(new PerformanceBenchmarkProgress(
                        stepIndex,
                        totalSteps,
                        imageSize,
                        $"Warming up {imageSize}px ({secondsLeft}s minimum, {inferenceCount} frames)",
                        Math.Clamp(Math.Max(requiredProgress, maxProgress), 0, 1)));
                    progressStopwatch.Restart();
                }

                if (warmupStopwatch.Elapsed >= BenchmarkWarmupMinimumDuration &&
                    inferenceCount >= BenchmarkWarmupMinimumInferences &&
                    IsBenchmarkWarmupStable(recentFrameTimes))
                {
                    break;
                }
            }
        }

        private static bool IsBenchmarkWarmupStable(IReadOnlyCollection<double> recentFrameTimes)
        {
            if (recentFrameTimes.Count < BenchmarkStabilityWindow)
                return false;

            double average = recentFrameTimes.Average();
            double max = recentFrameTimes.Max();
            return max <= Math.Max(100, average * 2.5);
        }

        private void ConfigureBenchmarkImageSize(int imageSize)
        {
            _currentImageSize = imageSize;
            NUM_DETECTIONS = CalculateNumDetections(imageSize);
            ReleaseInferenceBuffers();
        }

        private void RestoreBenchmarkState(
            int originalImageSize,
            int originalDetections,
            InferenceSession? originalSession,
            List<string>? originalOutputNames,
            bool originalUsingDirectML)
        {
            InferenceSession? benchmarkSession = _onnxModel;
            ConfigureBenchmarkImageSize(originalImageSize);
            _onnxModel = originalSession;
            _outputNames = originalOutputNames;
            _usingDirectML = originalUsingDirectML;
            NUM_DETECTIONS = originalDetections;

            if (!ReferenceEquals(benchmarkSession, originalSession))
            {
                benchmarkSession?.Dispose();
            }

            if (_onnxModel == null || _outputNames == null)
            {
                throw new InvalidOperationException("Original model session was unavailable after benchmark.");
            }
        }

        private void ReloadBenchmarkModelSession(InferenceSession? preservedSession)
        {
            InferenceSession? previousSession = _onnxModel;
            OnnxModelLoadResult loadedModel = OnnxModelSessionFactory.Load(_modelPath, _usingDirectML, _gpuContext, IMAGE_SIZE, _sourceInputs);
            _onnxModel = loadedModel.Session;
            _outputNames = loadedModel.OutputNames;

            if (!ReferenceEquals(previousSession, preservedSession))
            {
                previousSession?.Dispose();
            }
        }

        private async Task<PerformanceBenchmarkSizeResult> RunBenchmarkSampleAsync(
            TimeSpan duration,
            bool collectMetrics,
            CancellationToken cancellationToken,
            IProgress<PerformanceBenchmarkProgress>? progress = null,
            int stepIndex = 0,
            int totalSteps = 0,
            int imageSize = 0,
            string phase = "")
        {
            using var sampler = new ResourceUsageSampler();
            var sampleStopwatch = Stopwatch.StartNew();
            var peakWindowStopwatch = Stopwatch.StartNew();
            var progressStopwatch = Stopwatch.StartNew();
            int frameCount = 0;
            int peakWindowFrameCount = 0;
            double maxFps = 0;

            if (collectMetrics)
            {
                sampler.Start();
            }

            while (sampleStopwatch.Elapsed < duration)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var frameStopwatch = Stopwatch.StartNew();
                DetectAndSelect(out _, out _, out _, useMousePosition: false);
                frameStopwatch.Stop();
                bool ranInference = _lastPredictionRanInference;

                if (progress != null &&
                    progressStopwatch.ElapsedMilliseconds >= 250 &&
                    totalSteps > 0)
                {
                    double stepProgress = Math.Clamp(sampleStopwatch.Elapsed.TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
                    int secondsLeft = Math.Max(0, (int)Math.Ceiling((duration - sampleStopwatch.Elapsed).TotalSeconds));
                    progress.Report(new PerformanceBenchmarkProgress(
                        stepIndex,
                        totalSteps,
                        imageSize,
                        $"{phase} {imageSize}px ({secondsLeft}s left)",
                        stepProgress));
                    progressStopwatch.Restart();
                }

                if (!collectMetrics)
                    continue;

                if (!ranInference)
                    continue;

                frameCount++;
                peakWindowFrameCount++;

                if (peakWindowStopwatch.ElapsedMilliseconds >= 500)
                {
                    maxFps = Math.Max(maxFps, peakWindowFrameCount / peakWindowStopwatch.Elapsed.TotalSeconds);
                    peakWindowFrameCount = 0;
                    peakWindowStopwatch.Restart();
                }
            }

            if (!collectMetrics)
            {
                return new PerformanceBenchmarkSizeResult(
                    IMAGE_SIZE,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    false,
                    0);
            }

            TimeSpan sampleElapsed = sampleStopwatch.Elapsed;
            TimeSpan peakWindowElapsed = peakWindowStopwatch.Elapsed;
            sampleStopwatch.Stop();
            peakWindowStopwatch.Stop();

            ResourceUsageSummary resourceUsage = await sampler.FinishAsync();
            double averageFps = CalculateBenchmarkAverageFps(frameCount, sampleElapsed);
            if (peakWindowFrameCount > 0 && peakWindowElapsed.TotalSeconds > 0)
            {
                maxFps = Math.Max(maxFps, peakWindowFrameCount / peakWindowElapsed.TotalSeconds);
            }

            return new PerformanceBenchmarkSizeResult(
                IMAGE_SIZE,
                averageFps,
                Math.Max(maxFps, averageFps),
                resourceUsage.AverageCpuPercent,
                resourceUsage.PeakCpuPercent,
                resourceUsage.AverageGpuPercent,
                resourceUsage.PeakGpuPercent,
                resourceUsage.GpuAvailable,
                frameCount);
        }

        internal static double CalculateBenchmarkAverageFps(int frameCount, TimeSpan sampleElapsed)
        {
            return sampleElapsed.TotalSeconds > 0
                ? frameCount / sampleElapsed.TotalSeconds
                : 0;
        }
    }
}
