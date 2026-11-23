using Godot;

public interface ILanternMistDensity
{
    float GridMix { get; }
    float SampleDensity(Vector3 worldPosition);
}
