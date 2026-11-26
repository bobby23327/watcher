using Godot;

public interface IRainBasin
{
    void SetRainwater(float fill, float impacts);
    void ApplyPressure(float strength);
    bool Covers(Vector3 point);
}
