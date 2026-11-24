using Godot;
using System;

public partial class Footsteps : Node
{
    public enum Surface
    {
        Stone,
        Wood,
        Sand,
        Shallows,
    }

    public const string WoodGroup = "footstep_wood";
    public const string SandGroup = "footstep_sand";
    public const float SplashDepth = 0.075f;
    public const float FloorRayAbove = 0.28f;
    public const float FloorRayBelow = 0.58f;
    public const float WalkStep = 1.18f;
    public const float BriskStep = 1.62f;
    public const float WalkSpeed = 2.4f;
    public const float BriskSpeed = 4.2f;
    public const float StartStep = 0.36f;
    private const float FootOffset = 0.10f;
    private const float SoleReach = 0.20f;
    public readonly record struct Footfall(Node Collider, Vector3 Position, Vector3 Forward, bool Left, float Pace);
    public event Action<Footfall> Planted;
    public const float BaseGainDb = -8.0f;
    public const float GainVariationDb = 1.25f;
    public const float PitchVariation = 0.06f;
    public static readonly Godot.Collections.Dictionary<Footsteps.Surface, Godot.Collections.Array<AudioStream>> Clips = new()
    {
        [Surface.Stone] = new Godot.Collections.Array<AudioStream> { GD.Load<AudioStream>("res://game/footsteps/stone_left.wav"), GD.Load<AudioStream>("res://game/footsteps/stone_right.wav") },
        [Surface.Wood] = new Godot.Collections.Array<AudioStream> { GD.Load<AudioStream>("res://game/footsteps/wood_left.wav"), GD.Load<AudioStream>("res://game/footsteps/wood_right.wav") },
        [Surface.Sand] = new Godot.Collections.Array<AudioStream> { GD.Load<AudioStream>("res://game/footsteps/sand_left.wav"), GD.Load<AudioStream>("res://game/footsteps/sand_right.wav") },
        [Surface.Shallows] = new Godot.Collections.Array<AudioStream> { GD.Load<AudioStream>("res://game/footsteps/shallows_left.wav"), GD.Load<AudioStream>("res://game/footsteps/shallows_right.wav") }
    };
    private Godot.Collections.Array<AudioStreamPlayer> _feet;
    private int _nextFoot = 0;
    private float _remaining = StartStep;

    public override void _Ready()
    {
        _feet = new Godot.Collections.Array<AudioStreamPlayer> { GetNode<AudioStreamPlayer>("Left"), GetNode<AudioStreamPlayer>("Right") };
    }

    public void Advance(CharacterBody3D body, float groundedTravel, float waterDepth, bool swimming)
    {
        if (!(GodotObject.IsInstanceValid(body) && body.IsInsideTree()))
            throw new InvalidOperationException("Footsteps require an active character.");
        if (!(groundedTravel >= 0.0f && float.IsFinite(groundedTravel)))
            throw new InvalidOperationException("Travel must be finite and nonnegative.");
        if (!float.IsFinite(waterDepth))
            throw new InvalidOperationException("Footstep water depth must be finite.");
        if (swimming || !body.IsOnFloor())
        {
            _remaining = StartStep;
            return;
        }
        if (Mathf.IsZeroApprox(groundedTravel))
        {
            _remaining = Mathf.Min(_remaining, StartStep);
            return;
        }
        _remaining -= groundedTravel;
        if (_remaining > 0.0f)
            return;
        var speed = body.Velocity.Slide(body.UpDirection).Length();
        var pace = Mathf.Clamp(Mathf.InverseLerp(WalkSpeed, BriskSpeed, speed), 0.0f, 1.0f);
        PlantFoot(body, waterDepth, pace);
        _remaining += Mathf.Lerp(WalkStep, BriskStep, pace);
    }

    private void PlantFoot(CharacterBody3D body, float waterDepth, float pace)
    {
        bool left = _nextFoot == 0;
        var feet = body.GlobalPosition + body.GlobalBasis.X * (left ? -FootOffset : FootOffset);
        var up = body.UpDirection;
        var ray = PhysicsRayQueryParameters3D.Create(feet + up * FloorRayAbove, feet - up * FloorRayBelow, body.CollisionMask, new Godot.Collections.Array<Rid> { body.GetRid() });
        var hit = body.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        Surface ground;
        if (hit.Count != 0)
        {
            var collider = hit["collider"].As<Node>();
            var position = hit["position"].AsVector3();
            if (Mathf.Abs((feet - position).Dot(up)) <= SoleReach && hit["normal"].AsVector3().Dot(up) >= Mathf.Cos(body.FloorMaxAngle))
                Planted?.Invoke(new Footfall(collider, position, -body.GlobalBasis.Z, left, pace));
            ground = Classify(collider);
        }
        else ground = SupportingSurface(body);
        PlayStep(waterDepth >= SplashDepth ? Surface.Shallows : ground);
    }

    private static Surface SupportingSurface(CharacterBody3D body)
    {
        // A capsule can stand on a ledge even when the swinging foot misses it.
        var up = body.UpDirection;
        for (int index = 0; index < body.GetSlideCollisionCount(); index++)
        {
            var contact = body.GetSlideCollision(index);
            if (contact.GetNormal().Dot(up) >= Mathf.Cos(body.FloorMaxAngle))
                return Classify((Node)contact.GetCollider());
        }
        return Surface.Stone;
    }

    internal static Surface Classify(Node collider)
    {
        while (collider != null)
        {
            if (collider.IsInGroup(WoodGroup))
                return Surface.Wood;
            if (collider.IsInGroup(SandGroup))
                return Surface.Sand;
            collider = collider.GetParent();
        }
        return Surface.Stone;
    }

    private void PlayStep(Surface surface)
    {
        var voice = _feet[_nextFoot];
        voice.Stream = Clips[surface][_nextFoot];
        voice.VolumeDb = BaseGainDb + (float)GD.RandRange(-GainVariationDb, GainVariationDb);
        voice.PitchScale = 1.0f + (float)GD.RandRange(-PitchVariation, PitchVariation);
        // Headless fixed-step runs can finish before the audio mixer releases its queued voices.
        if (DisplayServer.GetName() != "headless")
        {
            voice.Play();
        }
        _nextFoot = (_nextFoot + 1) % _feet.Count;
    }
}
