using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Aimmy2.Class;
using InputLogic;
using Other;

namespace Aimmy2.RCS;

internal readonly record struct RcsStatusSnapshot(
    bool Enabled,
    bool AutoDetect,
    bool GsiListening,
    bool GsiConnected,
    string? ActiveWeapon,
    bool SmartSynergy,
    bool AiSynergyEngaged,
    int AmmoClip,
    bool AimWithFollowDot);

internal sealed class RcsCoordinator : IDisposable
{
    private const int VkLButton = 0x01;
    private const double FollowOffsetMark = 3.1;
    private const double AiActiveWindowMs = 60.0;

    internal static RcsCoordinator Instance { get; } = new();

    private readonly Cs2GsiService _gsi = new();
    private readonly Random _rng = new();
    private readonly object _patternLock = new();

    private Thread? _worker;
    private volatile bool _running;
    private volatile bool _disposed;

    // Cached pattern
    private string _cachedWeapon = string.Empty;
    private double _cachedSensitivity;
    private double _cachedIntensity;
    private RcsWeaponProfile? _cachedProfile;
    private List<RecoilPoint> _cachedPattern = [];

    // Live spray & synergy state (updated from RCS thread, read from AI/UI threads)
    private long _lastAiActiveTimestamp;
    private int _aiActiveFlag;
    private int _sprayingFlag;
    private long _compXBits;
    private long _compYBits;
    private long _rawRecoilXBits;
    private long _rawRecoilYBits;

    internal event Action<RcsStatusSnapshot>? StatusChanged;

    private RcsCoordinator()
    {
        _gsi.StateChanged += _ => NotifyStatusChanged();
    }

    internal void Start()
    {
        if (_disposed || _running)
            return;

        _gsi.Start();
        _running = true;
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "AimmyRcsWorker",
            Priority = ThreadPriority.AboveNormal
        };
        _worker.Start();
        NotifyStatusChanged();
    }

    internal void Stop()
    {
        if (!_running)
            return;

        _running = false;
        try
        {
            if (_worker != null && _worker.IsAlive)
                _worker.Join(1500);
        }
        catch { }
        _worker = null;
        ClearSprayState();
        _gsi.Stop();
        NotifyStatusChanged();
    }

    internal bool RegenerateGsiConfig() => Cs2GsiService.GenerateCs2GsiConfig(Cs2GsiService.DefaultPort);

    internal void NotifyAiTargetState(bool aiActivelyAiming, long timestamp)
    {
        if (aiActivelyAiming)
        {
            Volatile.Write(ref _lastAiActiveTimestamp, timestamp);
            Volatile.Write(ref _aiActiveFlag, 1);
        }
        else
        {
            Volatile.Write(ref _aiActiveFlag, 0);
        }
    }

    internal bool IsAiRecentlyAiming()
    {
        if (Volatile.Read(ref _aiActiveFlag) == 0)
            return false;
        long ts = Volatile.Read(ref _lastAiActiveTimestamp);
        return Stopwatch.GetElapsedTime(ts).TotalMilliseconds <= AiActiveWindowMs;
    }

    internal Vector2 GetCurrentAimPointOffset()
    {
        if (!AimSettings.RcsEnabled || !AimSettings.RcsSmartSynergy || Volatile.Read(ref _sprayingFlag) == 0)
            return Vector2.Zero;

        double compX = BitConverter.Int64BitsToDouble(Volatile.Read(ref _compXBits));
        double compY = BitConverter.Int64BitsToDouble(Volatile.Read(ref _compYBits));
        if (compX == 0 && compY == 0)
            return Vector2.Zero;

        double modifier = CalculateScreenModifier(DisplayManager.ScreenHeight > 0 ? DisplayManager.ScreenHeight : 1080);
        double strength = AimSettings.RcsSynergyStrength;
        return new Vector2((float)(compX / modifier * strength), (float)(compY / modifier * strength));
    }

    internal bool IsSpraying => Volatile.Read(ref _sprayingFlag) != 0;

    internal Vector2 GetFollowDotOffset(double screenHeight)
    {
        if (Volatile.Read(ref _sprayingFlag) == 0)
            return Vector2.Zero;

        double rawX = BitConverter.Int64BitsToDouble(Volatile.Read(ref _rawRecoilXBits));
        double rawY = BitConverter.Int64BitsToDouble(Volatile.Read(ref _rawRecoilYBits));
        double modifier = CalculateScreenModifier(screenHeight);
        double scale = AimSettings.RcsFollowDotScale;
        return new Vector2((float)(rawX / modifier * scale), (float)(rawY / modifier * scale));
    }

    private static double CalculateScreenModifier(double screenHeight)
    {
        double sens = Math.Max(0.05, AimSettings.RcsGameSensitivity);
        double h = screenHeight > 0 ? screenHeight : 1080.0;
        return FollowOffsetMark * RcsWeaponCatalog.SensitivityMultiplier / sens / h * 1080.0;
    }

    internal RcsStatusSnapshot GetStatusSnapshot()
    {
        var gsi = _gsi.CurrentState;
        string? weapon = ResolveActiveWeapon(out _);
        return new RcsStatusSnapshot(
            AimSettings.RcsEnabled,
            AimSettings.RcsGsiAutoDetect,
            _gsi.IsListening,
            gsi.Connected,
            weapon,
            AimSettings.RcsSmartSynergy,
            IsAiRecentlyAiming(),
            gsi.AmmoClip,
            AimSettings.RcsAimWithFollowDot);
    }

    internal void NotifyStatusChanged() => StatusChanged?.Invoke(GetStatusSnapshot());

    private string? ResolveActiveWeapon(out bool gsiBlocked)
    {
        gsiBlocked = false;
        if (AimSettings.RcsGsiAutoDetect)
        {
            var state = _gsi.CurrentState;
            if (!state.Connected || !state.IsAlive || state.AmmoClip <= 0 || string.IsNullOrEmpty(state.MappedWeapon))
            {
                gsiBlocked = true;
                return null;
            }
            return state.MappedWeapon;
        }

        return AimSettings.RcsWeapon;
    }

    private (RcsWeaponProfile? Profile, List<RecoilPoint> Pattern) GetPattern(string weaponName)
    {
        double sens = AimSettings.RcsGameSensitivity;
        double intensity = AimSettings.RcsIntensity;

        lock (_patternLock)
        {
            if (string.Equals(_cachedWeapon, weaponName, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(_cachedSensitivity - sens) < 1e-6 &&
                Math.Abs(_cachedIntensity - intensity) < 1e-6)
            {
                return (_cachedProfile, _cachedPattern);
            }

            _cachedWeapon = weaponName;
            _cachedSensitivity = sens;
            _cachedIntensity = intensity;
            _cachedProfile = RcsWeaponCatalog.GetProfile(weaponName);
            _cachedPattern = RcsWeaponCatalog.LoadSubdividedPattern(weaponName, sens, intensity);
            return (_cachedProfile, _cachedPattern);
        }
    }

    private void WorkerLoop()
    {
        TimeBeginPeriod(1);
        try
        {
            while (_running)
            {
                bool needTracking = AimSettings.RcsEnabled || AimSettings.FollowRcs || AimSettings.RcsAimWithFollowDot;
                if (!needTracking)
                {
                    ClearSprayState();
                    Thread.Sleep(50);
                    continue;
                }

                string? activeWeapon = ResolveActiveWeapon(out _);
                if (string.IsNullOrEmpty(activeWeapon))
                {
                    ClearSprayState();
                    Thread.Sleep(20);
                    continue;
                }

                if (!IsLeftMousePressed())
                {
                    ClearSprayState();
                    Thread.Sleep(1);
                    continue;
                }

                var (profile, pattern) = GetPattern(activeWeapon);
                if (profile == null || pattern.Count == 0)
                {
                    ClearSprayState();
                    Thread.Sleep(5);
                    continue;
                }

                bool completed = ExecuteSpraySequence(activeWeapon, profile, pattern);
                ClearSprayState();

                if (completed)
                {
                    while (_running &&
                           (AimSettings.RcsEnabled || AimSettings.FollowRcs || AimSettings.RcsAimWithFollowDot) &&
                           IsLeftMousePressed())
                    {
                        string? current = ResolveActiveWeapon(out _);
                        if (!string.Equals(current, activeWeapon, StringComparison.OrdinalIgnoreCase))
                            break;
                        Thread.Sleep(1);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogManager.Log(LogManager.LogLevel.Error, $"[RCS] 工作线程异常: {ex.Message}");
        }
        finally
        {
            ClearSprayState();
            TimeEndPeriod(1);
        }
    }

    private bool ExecuteSpraySequence(string weaponName, RcsWeaponProfile profile, List<RecoilPoint> pattern)
    {
        long beginTick = Stopwatch.GetTimestamp();
        double accumulatedMs = 0.0;
        double sumX = 0.0, sumY = 0.0;
        double compX = 0.0, compY = 0.0;
        double rawRecoilX = 0.0, rawRecoilY = 0.0;

        double scaleX = 1.0, scaleY = 1.0;
        double jitterMove = AimSettings.RcsJitterMovement;
        if (jitterMove > 0)
        {
            double sigma = (jitterMove / 100.0) / 2.0;
            scaleX = Math.Clamp(SampleGaussian(1.0, sigma), 0.5, 1.5);
            scaleY = Math.Clamp(SampleGaussian(1.0, sigma), 0.5, 1.5);
        }

        double jitterTimingMs = AimSettings.RcsJitterTiming;
        Volatile.Write(ref _sprayingFlag, 1);

        for (int i = 0; i < pattern.Count; i++)
        {
            if (!_running ||
                !(AimSettings.RcsEnabled || AimSettings.FollowRcs || AimSettings.RcsAimWithFollowDot) ||
                !IsLeftMousePressed())
                return false;

            string? current = ResolveActiveWeapon(out _);
            if (!string.Equals(current, weaponName, StringComparison.OrdinalIgnoreCase))
                return false;

            var point = pattern[i];
            if (i == 0)
            {
                double firstDelay = Math.Max(1.0, point.DelayMs / profile.SleepDivider - profile.SleepSuber);
                accumulatedMs = firstDelay;
                PrecisionSleepUntil(beginTick, accumulatedMs);
                continue;
            }

            double jDx = point.Dx * scaleX;
            double jDy = point.Dy * scaleY;

            // Follow RCS dot tracks bullet offset (upwards = negative screen Y when dy is negative)
            rawRecoilX += -jDx;
            rawRecoilY += jDy;
            Volatile.Write(ref _rawRecoilXBits, BitConverter.DoubleToInt64Bits(rawRecoilX));
            Volatile.Write(ref _rawRecoilYBits, BitConverter.DoubleToInt64Bits(rawRecoilY));

            double dxFloat = jDx;
            double dyFloat = -jDy; // Compensate downwards

            sumX += dxFloat;
            sumY += dyFloat;

            int dxInt = (int)sumX;
            int dyInt = (int)sumY;
            sumX -= dxInt;
            sumY -= dyInt;

            compX += dxFloat;
            compY += dyFloat;
            Volatile.Write(ref _compXBits, BitConverter.DoubleToInt64Bits(compX));
            Volatile.Write(ref _compYBits, BitConverter.DoubleToInt64Bits(compY));

            bool aiDrivingCrosshair = (AimSettings.RcsAimWithFollowDot || AimSettings.RcsSmartSynergy) && IsAiRecentlyAiming();
            if (AimSettings.RcsEnabled && !aiDrivingCrosshair && (dxInt != 0 || dyInt != 0))
                MouseManager.MoveRelative(dxInt, dyInt);

            if (i < pattern.Count - 1)
            {
                double stepDelay = Math.Max(1.0, point.DelayMs / profile.SleepDivider - profile.SleepSuber);
                double intermediateSleep = i <= profile.Multiple ? stepDelay / 2.0 : stepDelay * 2.0 / 3.0;
                PrecisionSleepMs(intermediateSleep);

                double delayTimeMs = stepDelay;
                if (jitterTimingMs > 0)
                    delayTimeMs = Math.Max(1.0, delayTimeMs + SampleGaussian(0.0, jitterTimingMs / 3.0));

                accumulatedMs += delayTimeMs;
                PrecisionSleepUntil(beginTick, accumulatedMs);
            }
        }

        return true;
    }

    private void ClearSprayState()
    {
        Volatile.Write(ref _sprayingFlag, 0);
        Volatile.Write(ref _compXBits, 0);
        Volatile.Write(ref _compYBits, 0);
        Volatile.Write(ref _rawRecoilXBits, 0);
        Volatile.Write(ref _rawRecoilYBits, 0);
    }

    private double SampleGaussian(double mean, double stdDev)
    {
        double u1 = 1.0 - _rng.NextDouble();
        double u2 = 1.0 - _rng.NextDouble();
        double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
        return mean + stdDev * z;
    }

    private static void PrecisionSleepMs(double durationMs)
    {
        if (durationMs <= 0) return;
        long start = Stopwatch.GetTimestamp();
        PrecisionSleepUntil(start, durationMs);
    }

    private static void PrecisionSleepUntil(long beginTick, double targetOffsetMs)
    {
        while (true)
        {
            double elapsedMs = Stopwatch.GetElapsedTime(beginTick).TotalMilliseconds;
            double remaining = targetOffsetMs - elapsedMs;
            if (remaining <= 0)
                return;

            if (remaining > 18.0)
                Thread.Sleep((int)Math.Floor(remaining - 14.0));
            else if (remaining > 4.0)
                Thread.Sleep(1);
            else if (remaining > 0.6)
                Thread.SpinWait(50);
        }
    }

    private static bool IsLeftMousePressed() => (GetAsyncKeyState(VkLButton) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint uMilliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint uMilliseconds);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _gsi.Dispose();
    }
}
