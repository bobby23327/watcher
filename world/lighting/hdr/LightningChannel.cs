using Godot;

[Tool]
public partial class LightningChannel : MultiMeshInstance3D
{
    private const int SpineSegments = 64;
    private const int ForkSegments = 16;
    private const int TwigSegments = 8;
    private const int ForkCount = 6;
    private const float CoreRadius = 0.78f;
    private readonly Vector3[] _spine = new Vector3[SpineSegments + 1];
    private readonly Vector3[] _fork = new Vector3[ForkSegments + 1];
    private readonly Vector3[] _twig = new Vector3[TwigSegments + 1];
    private ShaderMaterial _plasma;
    private int _strike;
    private int _used;

    public override void _Ready()
    {
        Hide();
        CastShadow = ShadowCastingSetting.Off;
        GIMode = GIModeEnum.Disabled;
        var tube = new CylinderMesh { TopRadius = 1, BottomRadius = 1, Height = 1, RadialSegments = 6, Rings = 0 };
        Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = tube };
        Multimesh.InstanceCount = SpineSegments + ForkCount * (ForkSegments + TwigSegments);
        _plasma = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/lighting/hdr/lightning_plasma.gdshader") };
        MaterialOverride = _plasma;
    }

    internal void Illuminate(LightningStrike strike, LightningPulse pulse)
    {
        Visible = strike.ReachesSea && pulse.Core > 0f;
        if (!Visible) return;
        if (_strike != strike.Number)
        {
            _strike = strike.Number;
            GlobalPosition = strike.Cloud;
            Rebuild(ToLocal(strike.End), strike.Number);
        }
        _plasma.SetShaderParameter("leader", pulse.Leader);
        _plasma.SetShaderParameter("core", pulse.Core);
        _plasma.SetShaderParameter("branches", pulse.Branches);
    }

    internal void Rebase(LightningStrike strike)
    {
        if (strike.ReachesSea && strike.Number == _strike) GlobalPosition = strike.Cloud;
    }

    private void Rebuild(Vector3 foot, int serial)
    {
        using var random = new RandomNumberGenerator { Seed = (ulong)serial };
        _used = 0;
        Subdivide(_spine, Vector3.Zero, foot, 0.17f, random);
        WritePath(_spine, CoreRadius, 0f, 1f, 0);
        int count = random.RandiRange(3, ForkCount);
        for (int i = 0; i < count; i++)
        {
            int joint = random.RandiRange(5, SpineSegments - 13);
            GrowFork(joint, random);
        }
        Multimesh.VisibleInstanceCount = _used;
    }

    private void GrowFork(int joint, RandomNumberGenerator random)
    {
        float start = (float)joint / SpineSegments;
        float azimuth = random.RandfRange(-Mathf.Pi, Mathf.Pi);
        var direction = new Vector3(Mathf.Cos(azimuth), random.RandfRange(-1.5f, -0.4f), Mathf.Sin(azimuth));
        float reach = random.RandfRange(48, 170) * (1f - 0.46f * start);
        var tip = _spine[joint] + direction * reach;
        Subdivide(_fork, _spine[joint], tip, 0.22f, random);
        WritePath(_fork, CoreRadius * 0.59f, start, 0.21f, 1);
        int forkJoint = random.RandiRange(4, 11);
        var split = direction.Rotated(Vector3.Up, random.RandfRange(0.62f, 1.48f)) * reach * 0.44f;
        Subdivide(_twig, _fork[forkJoint], _fork[forkJoint] + split, 0.24f, random);
        WritePath(_twig, CoreRadius * 0.32f, start + 0.08f, 0.12f, 1);
    }

    // Midpoint displacement preserves broad changes of heading underneath the finer kinks.
    private static void Subdivide(Vector3[] points, Vector3 from, Vector3 to, float kink, RandomNumberGenerator random)
    {
        int last = points.Length - 1;
        points[0] = from;
        points[last] = to;
        for (int span = last; span >= 2; span /= 2)
        {
            for (int i = 0; i < last; i += span)
            {
                var a = points[i];
                var b = points[i + span];
                var bend = new Vector3(random.RandfRange(-1, 1), random.RandfRange(-0.16f, 0.16f), random.RandfRange(-1, 1));
                points[i + span / 2] = (a + b) * 0.5f + bend * a.DistanceTo(b) * kink;
            }
        }
    }

    private void WritePath(Vector3[] points, float radius, float start, float span, int branch)
    {
        for (int i = 1; i < points.Length; i++)
        {
            float t = (i - 0.5f) / (points.Length - 1);
            var a = points[i - 1];
            var b = points[i];
            float width = radius * (branch == 0 ? 1f - 0.15f * t : 1f - 0.78f * t);
            var frame = new Basis(new Quaternion(Vector3.Up, (b - a).Normalized()));
            var scale = new Vector3(width, a.DistanceTo(b) + 0.7f * width, width);
            Multimesh.SetInstanceTransform(_used, new Transform3D(frame * Basis.FromScale(scale), (a + b) * 0.5f));
            Multimesh.SetInstanceCustomData(_used++, new Color(start + t * span, branch, 1f - branch * 0.69f * t, span / (points.Length - 1)));
        }
    }
}
