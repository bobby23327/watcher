using Godot;
using System;

public partial class Soundscape : Node3D
{
    public const float MuffledLevel = -12.0f;
    public const float GainResponse = 1.1f;
    public static readonly Godot.Collections.Array<float> SurfDb = new() { -13.0f, -4.0f, -54.0f };
    public static readonly Godot.Collections.Array<float> WindDb = new() { -19.0f, -4.0f, -58.0f };
    public static readonly Godot.Collections.Array<float> BellDb = new() { -9.0f, -6.0f, -60.0f };
    private Node3D _bellMount;
    private Node3D _motorMount;
    private WatchStation.SeaState _state = WatchStation.SeaState.BlueHour;
    private float _wallLoss = 0.0f;

    public override void _Ready()
    {
        SetProcess(false);
    }

    public void ListenTo(Node3D bellMount, Node3D motorMount)
    {
        if (!(bellMount != null && motorMount != null))
            throw new InvalidOperationException("The soundscape requires bell and motor anchors.");
        _bellMount = bellMount;
        _motorMount = motorMount;
        if (DisplayServer.GetName() == "headless")
            return;
        SetProcess(true);
        UpdateEmitters();
        GetNode<AudioStreamPlayer>("Surf").Play();
        GetNode<AudioStreamPlayer>("Wind").Play();
        GetNode<AudioStreamPlayer3D>("BuoyBell").Play();
        GetNode<AudioStreamPlayer3D>("Diesel").Play();
    }

    private void UpdateEmitters()
    {
        GetNode<AudioStreamPlayer3D>("BuoyBell").GlobalPosition = _bellMount.GlobalPosition;
        GetNode<AudioStreamPlayer3D>("Diesel").GlobalPosition = _motorMount.GlobalPosition;
    }

    public void SetWeather(WatchStation.SeaState state)
    {
        _state = state;
    }

    public void SetSheltered(bool inside)
    {
        _wallLoss = inside ? MuffledLevel : 0.0f;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        UpdateEmitters();
        var blend = 1.0f - Mathf.Exp(-GainResponse * delta);
        GetNode<AudioStreamPlayer>("Surf").VolumeDb = Mathf.Lerp(GetNode<AudioStreamPlayer>("Surf").VolumeDb, SurfDb[(int)_state] + _wallLoss, blend);
        GetNode<AudioStreamPlayer>("Wind").VolumeDb = Mathf.Lerp(GetNode<AudioStreamPlayer>("Wind").VolumeDb, WindDb[(int)_state] + _wallLoss, blend);
        GetNode<AudioStreamPlayer3D>("BuoyBell").VolumeDb = Mathf.Lerp(GetNode<AudioStreamPlayer3D>("BuoyBell").VolumeDb, BellDb[(int)_state] + _wallLoss, blend);
    }
}
