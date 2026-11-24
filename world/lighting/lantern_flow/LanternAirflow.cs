using Godot;
using System;

internal sealed class LanternAirflow
{
    private const int ProjectionIterations = 72;
    private const float GustAmplitude = 0.5f;
    private const float FairSpeed = 1.9f, SquallSpeed = 3.2f, CalmSpeedRatio = 0.23f;
    private readonly float[][] _east = AllocateFaces(), _south = AllocateFaces();
    private readonly float[][] _eastShear = AllocateFaces(), _southShear = AllocateFaces(), _lift = AllocateFaces();
    private readonly LanternFlowDomain _domain;
    public readonly float[][] Velocity = AllocateFaces();

    public LanternAirflow(LanternFlowDomain domain)
    {
        _domain = domain;
        for (int z = 0; z <= LanternFlowDomain.Depth; z++)
        for (int y = 0; y <= LanternFlowDomain.Height; y++)
        for (int x = 0; x <= LanternFlowDomain.Width; x++)
            SetWind(x, y, z);
        foreach (var field in new[] { _east, _south, _eastShear, _southShear, _lift })
            Project(field);
    }

    private static float[][] AllocateFaces() => new[] {
        new float[LanternFlowDomain.Volume], new float[LanternFlowDomain.Volume], new float[LanternFlowDomain.Volume] };

    private void SetWind(int x, int y, int z)
    {
        int i = LanternFlowDomain.Index(x,y,z);
        Vector3 p = LanternFlowDomain.Position(x,y,z);
        // A vertically sheared gust exchanges air through the single open bay.
        float shear = MathF.Sin((p.Y - LanternFlowDomain.Centre.Y) * 0.9f);
        if (_domain.FaceOpen[0][i])
        {
            _east[0][i] = 1f;
            _southShear[0][i] = -shear;
        }
        if (_domain.FaceOpen[2][i])
        {
            _south[2][i] = 1f;
            _eastShear[2][i] = shear;
        }
        if (_domain.FaceOpen[1][i])
            _lift[1][i] = 0.28f * MathF.Sin(p.X * 0.8f + p.Z * 0.4f);
    }

    private void Project(float[][] u)
    {
        float[] divergence = new float[LanternFlowDomain.Volume];
        float[] pressure = new float[LanternFlowDomain.Volume];
        foreach (int i in _domain.Cells)
            divergence[i] = u[0][i] - u[0][i - 1] + u[1][i] - u[1][i - LanternFlowDomain.Row]
                + u[2][i] - u[2][i - LanternFlowDomain.Slice];
        for (int iteration = 0; iteration < ProjectionIterations; iteration++)
            RelaxPressure(divergence, pressure);
        for (int a = 0; a < u.Length; a++)
        for (int i = 0; i < u[a].Length; i++)
            if (_domain.FaceOpen[a][i]) u[a][i] -= pressure[i + LanternFlowDomain.Strides[a]] - pressure[i];
    }

    private void RelaxPressure(float[] divergence, float[] p)
    {
        var fx = _domain.FaceOpen[0]; var fy = _domain.FaceOpen[1]; var fz = _domain.FaceOpen[2];
        const int y = LanternFlowDomain.Row, z = LanternFlowDomain.Slice;
        foreach (int i in _domain.Cells)
        {
            int count = _domain.OpenFaceCount[i];
            if (count == 0) continue;
            float sum = (fx[i] ? p[i + 1] : 0) + (fx[i - 1] ? p[i - 1] : 0)
                + (fy[i] ? p[i + y] : 0) + (fy[i - y] ? p[i - y] : 0)
                + (fz[i] ? p[i + z] : 0) + (fz[i - z] ? p[i - z] : 0);
            p[i] = (sum - divergence[i]) / count;
        }
    }

    internal static Vector2 PresetVentilation(Vector2 weather)
    {
        if (!weather.IsFinite() || weather != weather.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(weather));
        float speed = Mathf.Lerp(FairSpeed, SquallSpeed, weather.X) * Mathf.Lerp(1.0f, CalmSpeedRatio, weather.Y);
        return HorizontalWind.SeaBreeze.Heading * speed;
    }

    internal static float ShelteredSpeed(float windSpeed)
    {
        if (windSpeed <= HorizontalWind.FairSpeed)
            return FairSpeed * windSpeed / HorizontalWind.FairSpeed;
        float weight = Mathf.Clamp(Mathf.InverseLerp(HorizontalWind.FairSpeed, HorizontalWind.GaleSpeed, windSpeed), 0, 1);
        return Mathf.Lerp(FairSpeed, SquallSpeed, weight);
    }

    public void SetVentilation(float seconds, Vector2 wind)
    {
        if (!wind.IsFinite()) throw new ArgumentOutOfRangeException(nameof(wind));
        float speed = wind.Length();
        float gust = GustAmplitude * MathF.Sin(seconds * 0.57f) + 0.22f * MathF.Sin(seconds * 1.13f);
        // Pressure projection is linear for fixed walls, including when the external wind turns.
        for (int a = 0; a < Velocity.Length; a++)
        for (int i = 0; i < Velocity[a].Length; i++)
            Velocity[a][i] = wind.X * _east[a][i] + wind.Y * _south[a][i]
                + gust * (wind.X * _eastShear[a][i] + wind.Y * _southShear[a][i] + speed * _lift[a][i]);
    }
}
