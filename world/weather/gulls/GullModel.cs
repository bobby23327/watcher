using Godot;
using System;

internal enum GullClip { Glide, Flap, Land, Settle, Perch, Turn, Takeoff }

internal sealed class GullModel
{
    internal const float HalfSpan = 0.96f;
    internal const float FootHeight = 0.215f;
    private static readonly PackedScene Scene = GD.Load<PackedScene>("res://world/weather/gulls/silver_gull.tscn");
    private static readonly StringName[] Names = { "glide", "flap", "land", "settle", "perch", "turn", "takeoff" };
    private readonly AnimationPlayer _player;
    private readonly GullPoseModifier _trim;
    private readonly Node3D _root;
    private readonly double[] _lengths = new double[Names.Length];
    private readonly double _powerStart, _powerEnd;
    internal double ToeOff { get; }
    internal GullClip Clip { get; private set; } = GullClip.Glide;
    internal double Time { get; private set; }
    internal double Length(GullClip clip) => _lengths[(int)clip];
    internal bool Finished => Time >= Length(Clip);
    private double _pending;
    private bool _changed = true;

    internal GullModel(Node3D parent, int index)
    {
        _root = Scene.Instantiate<Node3D>();
        _root.Name = $"Gull{index:D2}";
        _root.Visible = false;
        parent.AddChild(_root);
        _player = _root.GetNode<AnimationPlayer>("AnimationPlayer");
        _player.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
        _trim = new GullPoseModifier();
        _player.GetNode<Skeleton3D>(_player.RootNode).AddChild(_trim);
        foreach (var clip in Enum.GetValues<GullClip>())
            _lengths[(int)clip] = _player.GetAnimation(Names[(int)clip]).Length;
        ToeOff = Marker(GullClip.Takeoff, "toe_off");
        _powerStart = Marker(GullClip.Flap, "power_start");
        _powerEnd = Marker(GullClip.Flap, "power_end");
        if (_powerEnd <= _powerStart) throw new InvalidOperationException("Invalid gull downstroke markers.");
    }

    private double Marker(GullClip clip, StringName name)
    {
        var animation = _player.GetAnimation(Names[(int)clip]);
        if (!animation.HasMarker(name)) throw new InvalidOperationException($"Missing {name} in gull clip {clip}.");
        return animation.GetMarkerTime(name);
    }

    internal float LiftFromStroke()
    {
        if (Clip != GullClip.Flap) return 0;
        double phase = Time % Length(Clip);
        if (phase <= _powerStart || phase >= _powerEnd) return 0;
        return (float)Math.Sin(Math.PI * (phase - _powerStart) / (_powerEnd - _powerStart));
    }

    internal void GripRail(bool supported, float dt) =>
        _trim.RailGrip = Mathf.MoveToward(_trim.RailGrip, supported ? 1 : 0, 6 * dt);

    internal void Advance(GullClip clip, double seconds)
    {
        Select(clip);
        Time += seconds;
        _pending += seconds;
    }

    internal void Land(float approachFraction)
    {
        Select(GullClip.Land);
        // The feet reach the support at the end of the authored approach even when the bird brakes early.
        double target = Mathf.Clamp(approachFraction, 0, 1) * Length(GullClip.Land);
        Advance(GullClip.Land, Math.Max(0, target - Time));
    }

    private void Select(GullClip clip)
    {
        if (Clip == clip) return;
        Clip = clip;
        Time = _pending = 0;
        _changed = true;
    }

    internal void Present(Transform3D placement, float bank, bool visible)
    {
        _root.Visible = visible;
        if (!visible) return;
        _root.Transform = placement;
        _trim.Bank = Clip is GullClip.Glide or GullClip.Flap ? bank : 0;
        if (_changed)
        {
            double blend = Clip is GullClip.Takeoff or GullClip.Settle ? 0.06 : 0.14;
            _player.Play(Names[(int)Clip], _player.IsPlaying() ? blend : 0);
        }
        // At accelerated island time physics takes substeps. Skin each bird only once after the last one.
        if (_changed || _pending > 0) _player.Advance(_pending);
        _pending = 0;
        _changed = false;
    }
}
