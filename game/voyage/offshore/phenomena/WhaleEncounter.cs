using Godot;
using System;

internal sealed class WhaleEncounter : SeaPhenomenon
{
    private const float DiveDistance = 160f;
    private const float DiveSeconds = 5.8f;
    private const float FootprintRadius = 18f;
    private const float FootprintSeconds = 40f;
    private const float SurfacingSpeed = 1.08f;
    private const float BreathPeriod = 13.4f;
    private const float BreathDuration = 2.45f;
    private const float BlowHeight = 6f;
    private static readonly Color DaySpray = new(0.83f, 0.89f, 0.91f);
    private static readonly Color NightSpray = new(0.23f, 0.30f, 0.36f);
    private readonly Ocean _sea;
    private readonly Node3D _root;
    private readonly MeshInstance3D _body;
    private readonly MeshInstance3D _spray;
    private readonly ShaderMaterial _sprayMaterial;
    private readonly Vector2 _swim;
    private readonly float _yaw;
    private WhaleEncounterPhase _phase;
    private float _phaseSeconds;
    private float _surface;

    internal WhaleEncounter(Node3D parent, Ocean sea, SeaPhenomenonMeshes assets, Vector2 chartPosition,
        Random random, Vector2 boatHeading) : base(SeaPhenomenonKind.Whale, chartPosition)
    {
        _sea = sea;
        float turn = Range(random, 0.78f, 1.59f) * (random.Next(2) == 0 ? 1f : -1f);
        _swim = boatHeading.Normalized().Rotated(turn);
        _yaw = Mathf.Atan2(-_swim.X, -_swim.Y);
        _root = AddRoot(parent, "SurfacingWhale");
        _body = SeaPhenomenonMeshes.Model("Humpback", assets.Whale);
        _root.AddChild(_body);
        _sprayMaterial = SeaPhenomenonMeshes.Material("whale_blow");
        _spray = new MeshInstance3D
        {
            Name = "Exhalation",
            Mesh = new QuadMesh { Size = new(5.4f, BlowHeight) },
            MaterialOverride = _sprayMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Layers = (uint)CoastalSubmersion.AirborneMask, ExtraCullMargin = 4f, Visible = false
        };
        _root.AddChild(_spray);
    }

    internal WhaleEncounterState State(Vector2 origin) => new(Point(ChartPosition - origin, _surface), _phase, _phaseSeconds);

    internal SeaPhenomenonPatch? Footprint(Vector2 origin)
    {
        if (_phase != WhaleEncounterPhase.Submerged || _phaseSeconds >= FootprintSeconds) return null;
        float remaining = 1f - Mathf.SmoothStep(5f, FootprintSeconds, _phaseSeconds);
        return new SeaPhenomenonPatch(ChartPosition - origin, FootprintRadius * 2f, FootprintRadius * 2f, _yaw,
            Opacity * remaining, _phaseSeconds);
    }

    protected override void Advance(in SeaPhenomenonFrame frame, float environmentDelta)
    {
        _phaseSeconds += frame.Delta;
        float distance = ChartPosition.DistanceTo(frame.BoatChart);
        if (_phase == WhaleEncounterPhase.Surfacing && distance <= DiveDistance)
            Enter(WhaleEncounterPhase.Diving);
        if (_phase == WhaleEncounterPhase.Diving && _phaseSeconds >= DiveSeconds)
            Enter(WhaleEncounterPhase.Submerged);
        if (_phase == WhaleEncounterPhase.Submerged)
        {
            _root.Hide();
            if (_phaseSeconds >= FootprintSeconds) Retire();
            return;
        }

        float speed = _phase == WhaleEncounterPhase.Diving
            ? SurfacingSpeed * (1f - Mathf.SmoothStep(1f, DiveSeconds, _phaseSeconds)) : SurfacingSpeed;
        ChartPosition += _swim * (speed * frame.Delta);
        Vector2 local = ChartPosition - frame.ChartOrigin;
        float detail = 1f - Mathf.SmoothStep(DiveDistance, 218f, distance);
        _surface = detail > 0f ? Mathf.Lerp(frame.Tide, _sea.SampleRenderedHeight(local), detail) : frame.Tide;
        _root.GlobalPosition = Point(local, _surface);
        PresentBody();
        PresentBlow(frame.NightFactor);
    }

    private void Enter(WhaleEncounterPhase phase) => (_phase, _phaseSeconds) = (phase, 0f);

    private void PresentBody()
    {
        float pitch = 0.03f * Mathf.Sin(Age * 0.64f);
        float sink = 0.58f - 0.13f * Mathf.Sin(Age * 0.70f);
        if (_phase == WhaleEncounterPhase.Diving)
        {
            pitch -= 0.71f * Mathf.SmoothStep(0.5f, 2.5f, _phaseSeconds)
                * (1f - Mathf.SmoothStep(3.65f, 5.65f, _phaseSeconds));
            sink += 2.05f * Mathf.SmoothStep(0.66f, 2.8f, _phaseSeconds)
                + 2.55f * Mathf.SmoothStep(2.9f, DiveSeconds, _phaseSeconds);
        }
        _body.Position = Vector3.Down * sink;
        _body.Rotation = new(pitch, _yaw, 0.045f * Mathf.Sin(Age * 0.48f));
        _body.Visible = Opacity > 0f;
        _body.Transparency = 1f - Opacity;
    }

    private void PresentBlow(float night)
    {
        float breath = _phase == WhaleEncounterPhase.Diving
            ? _phaseSeconds : Mathf.PosMod(_phaseSeconds - 0.9f, BreathPeriod);
        float mask = Mathf.SmoothStep(0.03f, 0.34f, breath) * (1f - Mathf.SmoothStep(0.82f, BreathDuration, breath)) * Opacity;
        _spray.Visible = mask > 0f;
        if (!_spray.Visible) return;
        Vector3 head = _body.Transform * new Vector3(0f, 0.77f, -3.35f);
        _spray.Position = new(head.X, Mathf.Max(0.12f, head.Y) + BlowHeight * 0.5f, head.Z);
        _sprayMaterial.SetShaderParameter("breath", new Vector2(breath / BreathDuration, mask));
        _sprayMaterial.SetShaderParameter("spray_pigment", DaySpray.Lerp(NightSpray, night));
    }

    internal override void Release() => FreeRoot(_root);
}
