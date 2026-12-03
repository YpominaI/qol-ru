namespace ServiceLib.Models.Dto;

internal sealed class SpeedTestEta
{
    private const double SampleInterval = 5;
    private const double MaxIdleTime = 20;
    private const double Smoothing = 0.3;

    private int _lastCompleted;
    private double _lastProgressAt;
    private int _sampleCompleted;
    private double _sampleAt;
    private double _rate;
    private double _estimatedFinish;

    public string Update(int completed, int total, TimeSpan elapsed)
    {
        var now = elapsed.TotalSeconds;
        if (completed > _lastCompleted)
        {
            _lastCompleted = completed;
            _lastProgressAt = now;
        }

        if (completed <= 0 || completed >= total || now - _lastProgressAt >= MaxIdleTime
            || (_rate == 0 && completed < Math.Min(4, total - 1)))
        {
            return string.Empty;
        }

        // A window spans bursts of concurrent results. Carry idle time into the next sample.
        var sampleDuration = now - _sampleAt;
        if (completed > _sampleCompleted && sampleDuration >= SampleInterval)
        {
            var sampleRate = (completed - _sampleCompleted) / sampleDuration;
            _rate = _rate > 0 ? _rate + Smoothing * (sampleRate - _rate) : sampleRate;
            _estimatedFinish = now + (total - completed) / _rate;
            _sampleAt = now;
            _sampleCompleted = completed;
        }
        if (_rate == 0 || _estimatedFinish <= now)
        {
            return string.Empty;
        }

        var remaining = TimeSpan.FromSeconds(Math.Ceiling(_estimatedFinish - now));
        var clock = remaining.TotalHours >= 1
            ? $"{(long)remaining.TotalHours}:{remaining.Minutes:00}:{remaining.Seconds:00}"
            : $"{remaining.Minutes}:{remaining.Seconds:00}";
        return $"≈ {clock}";
    }
}
