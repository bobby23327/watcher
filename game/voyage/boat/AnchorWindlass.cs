using Godot;
using System;
using Watcher.Domain.Acoustics;

internal sealed partial class AnchorWindlass : Node3D
{
    private enum Operation { Idle, Lowering, Raising }

    private const float IndicatorEnergy = 3.4f;
    private const float MotorButtonTravel = 0.003f;
    private const float LoweringPitch = 1.04f;
    private const float RaisingPitch = 0.88f;
    private const float MotorFadeInSeconds = 0.22f;
    private const float MotorFadeOutSeconds = 0.34f;
    private const float SilentMotorFade = 0.002f;
    private const float GypsyPitchRadius = 0.055f;
    private const float RollerRadius = 0.034f;
    private const float RollerArcLength = Mathf.Pi * RollerRadius / 2f;
    private const float ChainLeadLength = 0.203f;
    private const float StowedChainDrop = 0.025f;
    private const float VisiblePayout = 1.48f;
    private const float LinkPitch = 0.043f;
    private const float LinkAspectRatio = 1.22f;
    private const int LinkCapacity = (int)((ChainLeadLength + RollerArcLength + StowedChainDrop + VisiblePayout) / LinkPitch) + 1;
    private static readonly Vector3 RollerAxis = new(0.012f, 0.132f, -0.192f);
    private static readonly Vector3 RollerExit = RollerAxis + Vector3.Forward * RollerRadius;
    private static readonly Vector3 ChainLead = RollerAxis + Vector3.Up * RollerRadius + Vector3.Back * ChainLeadLength;

    private Marker3D _control;
    private Node3D _gypsy, _anchor, _button;
    private MultiMesh _links;
    private StandardMaterial3D _stowedLens, _deployedLens;
    private AudioStreamPlayer3D _motor;
    private ImmersionAudio _audio;
    private Vector3 _releasedButton;
    private Operation _operation;
    private bool _anchored;
    private float _deployment;
    private float _motorBaseLinear = 1f;
    private float _motorFade;

    internal Vector3 ControlPosition
    {
        get
        {
            RequireReady();
            return _control.GlobalPosition;
        }
    }

    public override void _Ready()
    {
        _control = GetNode<Marker3D>("Panel/Control");
        _button = GetNode<Node3D>("Panel/RunButton");
        _releasedButton = _button.Position;
        _gypsy = GetNode<Node3D>("Gypsy");
        _anchor = GetNode<Node3D>("Anchor");
        _stowedLens = ReadLens("Panel/StowedLens");
        _deployedLens = ReadLens("Panel/DeployedLens");
        _motor = GetNode<AudioStreamPlayer3D>("Motor");
        _motorBaseLinear = Mathf.DbToLinear(_motor.VolumeDb);
        _motorFade = 0f;
        _links = GetNode<MultiMeshInstance3D>("Chain").Multimesh;
        if (_links is not { ResourceLocalToScene: true, TransformFormat: MultiMesh.TransformFormatEnum.Transform3D })
            throw new InvalidOperationException("The windlass requires a scene-local 3D chain mesh.");
        _links.InstanceCount = LinkCapacity;
        _links.CustomAabb = new Aabb(ChainLead, Vector3.Zero).Expand(AnchorPosition(VisiblePayout)).Grow(LinkPitch);
        SetIndicators(false);
        SetDeployment(0f, snap: true);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (_audio == null || !AcousticPlayback.Enabled)
        {
            SetProcess(false);
            return;
        }
        bool moving = _operation != Operation.Idle;
        float target = moving ? 1f : 0f;
        float duration = moving ? MotorFadeInSeconds : MotorFadeOutSeconds;
        _motorFade = Mathf.MoveToward(_motorFade, target, (float)delta / duration);
        if (!moving && _motorFade <= SilentMotorFade)
        {
            _motorFade = 0f;
            _motor.VolumeLinear = 0f;
            _audio.Voices.Stop(_motor);
            SetProcess(false);
            return;
        }
        _motor.VolumeLinear = _motorBaseLinear * _motorFade * _motorFade;
        if (moving && _motorFade >= 1f)
        {
            _motorFade = 1f;
            _motor.VolumeLinear = _motorBaseLinear;
            SetProcess(false);
        }
    }

    public override void _ExitTree()
    {
        _audio?.Voices.Detach(_motor);
        _operation = Operation.Idle;
        _motorFade = 0f;
        SetProcess(false);
        _button.Position = _releasedButton;
        RequestReady();
    }

    internal void BindAudio(ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        RequireReady();
        if (_motor.Stream is not AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Forward })
            throw new InvalidOperationException("The windlass requires a baked motor loop.");
        _audio = audio;
        _motor.Bus = audio.WorldEffectsBus;
    }

    internal void Present(bool anchored, float motion)
    {
        if (!float.IsFinite(motion) || motion is < -1f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(motion));
        RequireReady();
        if (anchored != _anchored) SetIndicators(anchored);
        SetOperation(motion switch
        {
            > 0f => Operation.Lowering,
            < 0f => Operation.Raising,
            _ => Operation.Idle
        });
        float deployment = _operation switch
        {
            Operation.Lowering => motion,
            Operation.Raising => 1f + motion,
            _ => anchored ? 1f : 0f
        };
        if (deployment != _deployment)
            SetDeployment(deployment, snap: _operation == Operation.Idle);
    }

    private void RequireReady()
    {
        if (!IsNodeReady()) throw new InvalidOperationException("Add the windlass to the scene before using it.");
    }

    private StandardMaterial3D ReadLens(string path)
    {
        if (GetNode<MeshInstance3D>(path).MaterialOverride is StandardMaterial3D { ResourceLocalToScene: true, EmissionEnabled: true } material)
            return material;
        throw new InvalidOperationException($"Windlass lens {path} requires a scene-local emissive material.");
    }

    private void SetIndicators(bool anchored)
    {
        _anchored = anchored;
        _stowedLens.EmissionEnergyMultiplier = anchored ? 0f : IndicatorEnergy;
        _deployedLens.EmissionEnergyMultiplier = anchored ? IndicatorEnergy : 0f;
    }

    private void SetOperation(Operation operation)
    {
        if (operation == _operation) return;
        _operation = operation;
        bool moving = operation != Operation.Idle;
        _button.Position = _releasedButton + Vector3.Forward * (moving ? MotorButtonTravel : 0f);
        if (_audio == null || !AcousticPlayback.Enabled) return;
        if (!moving)
        {
            if (_motor.Playing || _motorFade > SilentMotorFade) SetProcess(true);
            return;
        }
        _motor.PitchScale = operation == Operation.Lowering ? LoweringPitch : RaisingPitch;
        if (!_motor.Playing)
        {
            _motorFade = SilentMotorFade;
            _motor.VolumeLinear = _motorBaseLinear * _motorFade;
            _audio.Voices.Play(_motor, AcousticVoiceClass.Focus, loop: true);
        }
        SetProcess(true);
    }

    private void SetDeployment(float deployment, bool snap)
    {
        _deployment = deployment;
        float payout = deployment * VisiblePayout;
        _gypsy.Rotation = new Vector3(-payout / GypsyPitchRadius, 0f, 0f);
        _anchor.Position = AnchorPosition(payout);
        SetChain(ChainLeadLength + RollerArcLength + StowedChainDrop + payout, snap);
        if (!snap) return;
        _gypsy.ResetPhysicsInterpolation();
        _anchor.ResetPhysicsInterpolation();
    }

    private void SetChain(float length, bool snap)
    {
        int count = (int)(length / LinkPitch + 0.5f);
        int previousCount = _links.VisibleInstanceCount;
        for (int index = 0; index < count; index++)
        {
            float distance = length - LinkPitch * (index + 0.5f);
            (Vector3 position, Vector3 along) = ChainPath(distance);
            Vector3 across = index % 2 == 0 ? Vector3.Right : along.Cross(Vector3.Right);
            _links.SetInstanceTransform(index, new Transform3D(new Basis(across, along.Cross(across), along * LinkAspectRatio), position));
            if (!snap && index >= previousCount) _links.ResetInstancePhysicsInterpolation(index);
        }
        _links.VisibleInstanceCount = count;
        if (snap) _links.ResetInstancesPhysicsInterpolation();
    }

    private static Vector3 AnchorPosition(float payout) => RollerExit + Vector3.Down * (StowedChainDrop + payout);

    private static (Vector3 Position, Vector3 Along) ChainPath(float distance)
    {
        if (distance < ChainLeadLength)
            return (ChainLead + Vector3.Forward * distance, Vector3.Forward);
        float aroundRoller = distance - ChainLeadLength;
        if (aroundRoller >= RollerArcLength)
            return (RollerExit + Vector3.Down * (aroundRoller - RollerArcLength), Vector3.Down);
        float angle = aroundRoller / RollerRadius;
        float sine = Mathf.Sin(angle), cosine = Mathf.Cos(angle);
        Vector3 radial = new(0f, cosine, -sine);
        Vector3 tangent = new(0f, -sine, -cosine);
        return (RollerAxis + radial * RollerRadius, tangent);
    }
}
