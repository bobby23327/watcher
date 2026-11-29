using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class PorchPressureDoor : AnimatableBody3D
{
    internal const float OpenAngle = -1.35f;
    private const float DoorWidth = 1.4f;
    private const float PassageSeconds = 1.35f;
    private const float Reach = 2.35f;
    private const float BraceSpeed = 7f;
    private const float FullPressureSpeed = 18f;
    private static readonly Vector3 Grip = new(0.92f, 1.11f, 0);
    private AudioStreamPlayer3D _hinge;
    private AudioStreamPlayer3D _strike;
    private ImmersionAudio _audio;
    private Label3D _hint;
    private float _passageTime;
    private float _closingTravel;
    internal float Opening => Rotation.Y / OpenAngle;
    internal Vector3 GripPosition => ToGlobal(Grip);

    internal KeeperHandContact PalmContact(KeeperHand hand, Vector3 operatorPosition)
    {
        var door = GetGlobalTransformInterpolated();
        float sign = (door.AffineInverse() * operatorPosition).Z >= 0 ? 1 : -1;
        bool wheelSide = sign > 0;
        var local = wheelSide ? Grip + new Vector3(-.10f, .10f, .19f) : Grip + new Vector3(0, .05f, -.065f);
        var basis = KeeperArmSolver.SurfaceBasis(hand, door.Basis.Z * sign, door.Basis.Y);
        return new(new Transform3D(basis, door * local), wheelSide ? KeeperGrip.Cylinder : KeeperGrip.Palm, .021f, .7f);
    }
    internal event Action<float> Slammed;

    public override void _Ready()
    {
        _hinge = GetNode<AudioStreamPlayer3D>("Hinge");
        _strike = GetNode<AudioStreamPlayer3D>("Strike");
        _hint = GetNode<Label3D>("PushHint");
    }

    internal float Pressure(Vector2 velocity)
    {
        var wind = new Vector3(velocity.X, 0f, velocity.Y);
        // The wind does work across the whole arc from the jamb to the open stop.
        var outward = GetParentNode3D().GlobalBasis * Vector3.Back.Rotated(Vector3.Up, OpenAngle * 0.5f);
        return Mathf.SmoothStep(BraceSpeed, FullPressureSpeed, -wind.Dot(outward.Normalized()));
    }

    internal bool InReach(Camera3D eye) => eye.GlobalPosition.DistanceSquaredTo(GripPosition) <= Reach * Reach;

    internal bool FacingGrip(Camera3D eye, Godot.Collections.Array<Rid> excluded)
    {
        var grip = GripPosition;
        if (!InReach(eye) || (-eye.GlobalBasis.Z).Dot(eye.GlobalPosition.DirectionTo(grip)) < 0.42f)
            return false;
        using var ray = PhysicsRayQueryParameters3D.Create(eye.GlobalPosition, grip, uint.MaxValue, excluded);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.Count == 0 || hit["collider"].AsGodotObject() == this;
    }

    internal void MarkGrip(bool visible) => _hint.Visible = visible;

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio;
        _hinge.Bus = _strike.Bus = audio.LocalBus;
    }

    internal void Advance(float delta, float pressure, bool pushing, Vector3 feet, CapsuleShape3D playerShape)
    {
        float opening = Opening;
        if ((pushing && opening >= 0.99f) || (_passageTime > 0 && InPassage(feet))) _passageTime = PassageSeconds;
        else _passageTime = Mathf.MoveToward(_passageTime, 0, delta);
        bool open = pressure <= 0f || pushing || _passageTime > 0f;
        float speed = open ? 1f / Mathf.Lerp(0.52f, 1.95f, pressure) : Mathf.Lerp(0.8f, 2.7f, pressure);
        float next = Mathf.MoveToward(opening, open ? 1f : 0f, speed * delta);
        if (next != opening && BlockedByPlayer(feet, playerShape, opening, next))
            next = opening;
        Rotation = new Vector3(0, next * OpenAngle, 0);
        UpdateSound(opening, next, pressure);
    }

    private bool InPassage(Vector3 feet)
    {
        var local = GetParentNode3D().ToLocal(feet) - Position;
        return local.Y is > -0.3f and < 2.3f && local.X is > 0.1f and < DoorWidth
            && local.Z is > -0.65f and < 1.55f;
    }

    private bool BlockedByPlayer(Vector3 feet, CapsuleShape3D shape, float from, float to)
    {
        var local = GetParentNode3D().ToLocal(feet) - Position;
        if (local.Y > 2.4f || local.Y + shape.Height < 0.08f) return false;
        var position = new Vector2(local.X, local.Z);
        float before = Clearance(position, from);
        // A player touching the door can still pull it away from their body.
        float after = Clearance(position, to);
        return after < shape.Radius + 0.03f && after <= before;
    }

    private static float Clearance(Vector2 player, float opening)
    {
        Vector2 local = player.Rotated(OpenAngle * opening);
        var panel = new Vector2(Mathf.Clamp(local.X, 0f, DoorWidth), Mathf.Clamp(local.Y, -0.065f, 0.065f));
        var wheel = new Vector2(Mathf.Clamp(local.X, 0.66f, 1.18f), Mathf.Clamp(local.Y, 0.065f, 0.25f));
        return Mathf.Min(local.DistanceTo(panel), local.DistanceTo(wheel));
    }

    private void UpdateSound(float previous, float next, float pressure)
    {
        bool turning = !Mathf.IsEqualApprox(next, previous);
        if (!turning)
        {
            if (_audio != null) _audio.Voices.Stop(_hinge);
            else if (_hinge.Playing) _hinge.Stop();
            return;
        }
        if (!_hinge.Playing) Play(_hinge, loop: true);
        _hinge.PitchScale = next > previous ? Mathf.Lerp(1.0f, 0.74f, pressure) : 1.22f;
        _closingTravel = next < previous ? _closingTravel + previous - next : 0;
        if (next > 0 || _closingTravel < 0.025f) return;
        float impact = Mathf.Clamp(Mathf.Sqrt(_closingTravel * pressure), 0f, 1f);
        _strike.VolumeDb = Mathf.Lerp(-19f, -4f, impact);
        Play(_strike);
        Slammed?.Invoke(impact);
    }

    private void Play(AudioStreamPlayer3D voice, bool loop = false)
    {
        if (_audio == null) { voice.Play(); return; }
        voice.Bus = _audio.NearBus;
        _audio.Voices.Play(voice, AcousticVoiceClass.Focus, loop);
    }
}
