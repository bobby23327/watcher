using Watcher.Domain.Voyage;

public interface IWaveRhythmController
{
    WaveRhythmConfig Config { get; }
    bool Enabled { get; set; }
    WaveRhythmOutput LastOutput { get; }
    void ApplyConfig(WaveRhythmConfig config);
    string FormatStatus();
}
