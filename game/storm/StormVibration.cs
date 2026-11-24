using Godot;
using System.Collections.Generic;

internal sealed class StormVibration
{
    private const float RefreshSeconds = 0.075f;
    private readonly HashSet<int> _running = new();
    private float _refreshIn, _pulse;

    internal void Strike(float strength)
    {
        _pulse = Mathf.Max(_pulse, strength);
        _refreshIn = 0;
    }

    internal void Advance(float delta, float structure, float localLoad)
    {
        _refreshIn -= delta;
        if (_refreshIn <= 0)
        {
            _refreshIn = RefreshSeconds;
            float low = 0.055f * structure + 0.055f * localLoad;
            if (low + _pulse < 0.008f) Stop();
            else foreach (int pad in Input.GetConnectedJoypads())
            {
                Input.StartJoyVibration(pad, _pulse * 0.80f, Mathf.Min(1f, low + _pulse * 0.28f), 2 * RefreshSeconds);
                _running.Add(pad);
            }
        }
        _pulse *= Mathf.Exp(-16f * delta);
    }

    internal void Stop()
    {
        foreach (int pad in _running) Input.StopJoyVibration(pad);
        _running.Clear();
        _pulse = 0;
    }
}
