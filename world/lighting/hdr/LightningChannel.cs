using Godot;

[Tool]
public partial class LightningChannel : MultiMeshInstance3D
{
    private const int TrunkSegments = 18;
    private const int BranchSegments = 5;
    private const int BranchJunction = 7;
    private const float CloudBaseMetres = 1150.0f;
    private const float OffshoreDistanceMetres = 610.0f;
    private const float TrunkRadiusMetres = 1.1f;
    private const float PeakRadiance = 64.0f;
    private const float VisibleFlashFloor = 0.0005f;
    private readonly StandardMaterial3D _plasma = new()
    {
        AlbedoColor = Colors.Black,
        EmissionEnabled = true,
        Emission = new Color(0.81f, 0.89f, 1.0f),
        SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled
    };
    private int _strike = -1;

    public override void _Ready()
    {
        Visible = false;
        CastShadow = ShadowCastingSetting.Off;
        GIMode = GIModeEnum.Disabled;
        var tube = new CylinderMesh { TopRadius = 1, BottomRadius = 1, Height = 1, RadialSegments = 5, Rings = 0 };
        Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = tube };
        Multimesh.InstanceCount = TrunkSegments + BranchSegments;
        MaterialOverride = _plasma;
    }

    public void Illuminate(float flash, int strike, Vector3 toSource)
    {
        Visible = flash > VisibleFlashFloor;
        if (!Visible)
            return;
        if (_strike != strike)
        {
            _strike = strike;
            Rebuild(strike, new Vector3(toSource.X, 0, toSource.Z).Normalized());
        }
        _plasma.EmissionEnergyMultiplier = flash * PeakRadiance;
    }

    private void Rebuild(int strike, Vector3 bearing)
    {
        using var rng = new RandomNumberGenerator { Seed = (ulong)strike + 1 };
        var azimuth = bearing.Rotated(Vector3.Up, rng.RandfRange(-0.32f, 0.32f));
        var foot = azimuth * OffshoreDistanceMetres;
        var start = foot + Vector3.Up * CloudBaseMetres;
        var joint = start;
        var branchOrigin = start;
        for (int i = 0; i < TrunkSegments; i++)
        {
            var end = start.Lerp(foot, (i + 1.0f) / TrunkSegments);
            end += new Vector3(rng.RandfRange(-23, 23), 0, rng.RandfRange(-18, 18));
            SetSegment(i, joint, end, TrunkRadiusMetres);
            joint = end;
            if (i == BranchJunction)
                branchOrigin = joint;
        }
        BuildFork(branchOrigin, azimuth.Cross(Vector3.Up), rng);
    }

    private void BuildFork(Vector3 joint, Vector3 sideways, RandomNumberGenerator rng)
    {
        for (int i = 0; i < BranchSegments; i++)
        {
            var end = joint + sideways * rng.RandfRange(9, 28) + Vector3.Down * rng.RandfRange(18, 39);
            var taper = 1.0f - (float)i / BranchSegments;
            SetSegment(TrunkSegments + i, joint, end, TrunkRadiusMetres * taper * 0.58f);
            joint = end;
        }
    }

    private void SetSegment(int index, Vector3 start, Vector3 end, float radius)
    {
        var axis = end - start;
        var frame = new Basis(new Quaternion(Vector3.Up, axis.Normalized()));
        var scaled = frame * Basis.FromScale(new Vector3(radius, axis.Length(), radius));
        Multimesh.SetInstanceTransform(index, new Transform3D(scaled, (start + end) * 0.5f));
    }
}
