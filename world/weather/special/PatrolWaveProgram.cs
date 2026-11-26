using System;

internal sealed class PatrolWaveProgram(int seed)
{
    private readonly Random _random = new(seed);
    private float _untilSet = 180f, _stormSeconds, _untilRogue = 135f;
    private float _wallSurvey;
    internal bool Enabled { get; set; }

    internal void Advance(float waveSeconds, float storm, float calm, Ocean ocean)
    {
        if (!Enabled || waveSeconds <= 0 || calm > 0) return;
        _untilSet -= waveSeconds;
        if (_untilSet <= 0)
        {
            ocean.StartPatrolWave(SpecialWave.CleanupSet);
            _untilSet = 180f + _random.NextSingle() * 180f;
        }
        if (storm < 0.35f)
        {
            _stormSeconds = _wallSurvey = 0;
            if (ocean.SpecialWaves.Active(SpecialWave.Clapotis)) ocean.StopWave(SpecialWave.Clapotis);
            return;
        }
        if (storm < 0.65f) return;
        _stormSeconds += waveSeconds;
        _wallSurvey -= waveSeconds;
        if (_wallSurvey <= 0 && !ocean.SpecialWaves.Active(SpecialWave.Clapotis))
        {
            ocean.StartPatrolWave(SpecialWave.Clapotis);
            _wallSurvey = 10f;
        }
        if (_stormSeconds < _untilRogue) return;
        ocean.StartPatrolWave(SpecialWave.RogueWave);
        _stormSeconds = 0;
        _untilRogue = 135f + _random.NextSingle() * 135f;
    }
}
