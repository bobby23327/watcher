using Godot;

public interface IRainBasin
{
    void SetRainwater(float fill, float impacts);
    bool Covers(Vector3 point);
}
