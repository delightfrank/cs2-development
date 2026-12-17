using System.Diagnostics;
using System.Drawing;

namespace InputLogic
{
    internal sealed class PointerMotion
    {
        private const double ReferenceFramesPerSecond = 60;

        private long? _previousTime;
        private Axis _x, _y;
        private bool _paused;

        internal void Pause(long timestamp)
        {
            _previousTime = timestamp;
            // Retain the settled EMA and fractional pixels. Step validates the
            // next observation's direction and caps the resumed interval.
            _paused = true;
        }

        internal void Reset()
        {
            _previousTime = null;
            _x = _y = default;
            _paused = false;
        }

        internal Point Step(PointF command, PointF observedError, long timestamp, double smoothing, int jitterX, int jitterY)
        {
            double frames = _previousTime is long previous
                ? Math.Clamp(ReferenceFramesPerSecond * Stopwatch.GetElapsedTime(previous, timestamp).TotalSeconds, 0, 4) : 1;
            if (_paused) frames = Math.Min(1, frames);
            _paused = false;
            _previousTime = timestamp;
            return new Point(_x.Step(command.X, observedError.X, jitterX, smoothing, frames),
                _y.Step(command.Y, observedError.Y, jitterY, smoothing, frames));
        }

        private struct Axis
        {
            private const double MaxStepPerFrame = 150;
            private const double DeadbandPx = 1.5;
            private const double SoftZoneEndPx = 4.0;
            private const double IntegralRate = 0.14;
            private const double MaxIntegralFactor = 2.0;

            private double _filtered, _remainder, _integral;
            private int _direction;

            public int Step(double command, float error, int jitter, double smoothing, double frames)
            {
                int direction = Math.Sign(error);
                double magnitude = Math.Abs((double)error);
                // Inside deadband, suppress micro-jitter oscillations around target center.
                if (magnitude <= DeadbandPx)
                {
                    this = default;
                    return 0;
                }
                if (direction != _direction)
                {
                    this = default;
                    _direction = direction;
                }
                if (frames == 0) return 0;

                double softScale = magnitude < SoftZoneEndPx
                    ? (magnitude - DeadbandPx) / (SoftZoneEndPx - DeadbandPx)
                    : 1.0;

                // Allow Kalman lead speed above current instantaneous error to eliminate strafing lag.
                double maxLeadSpeed = Math.Min(MaxStepPerFrame, Math.Max(magnitude, Math.Abs(command)));
                double rawSpeed = Math.Clamp(command * direction, 0, maxLeadSpeed) * softScale;

                if (magnitude >= SoftZoneEndPx)
                    _integral = Math.Min(magnitude * MaxIntegralFactor, _integral + magnitude * IntegralRate * frames);
                else
                    _integral *= Math.Pow(0.5, frames);

                double speed = Math.Clamp(rawSpeed + _integral, 0, maxLeadSpeed);
                if (_filtered == 0 || speed == 0 || smoothing >= 1)
                    _filtered = speed;
                else
                    _filtered += (1 - Math.Pow(1 - Math.Clamp(smoothing, 0, 1), frames)) * (speed - _filtered);

                // Preserve fractional corrections. Jitter may vary a larger step by at most half.
                int jitterLimit = (int)(Math.Abs(_filtered) / 2);
                jitter = Math.Clamp(jitter, -jitterLimit, jitterLimit);
                double adjusted = Math.Clamp(_filtered + direction * jitter, 0, maxLeadSpeed);
                double delta = frames == 1
                    ? adjusted
                    : (adjusted <= magnitude
                        ? magnitude * (1 - Math.Pow(1 - adjusted / magnitude, frames))
                        : adjusted * Math.Min(frames, 1.5));

                double outputLimit = Math.Floor(Math.Max(magnitude, adjusted) + 0.5);
                double desired = Math.Min(Math.Min(outputLimit, Math.Max(1, MaxStepPerFrame * frames)), delta + _remainder);
                int step = (int)desired;
                _remainder = desired - step;
                return direction * step;
            }
        }
    }
}
