using Godot;
using System;

internal sealed class LanternAirflow
{
    private const int ProjectionIterations = 72;
    private const float GustAmplitude = 0.5f;
    private const float FairSpeed = 1.9f, SquallSpeed = 3.2f, CalmSpeedRatio = 0.23f;
    private static readonly Vector3 SeaWind = new(0.8105f, 0f, -0.5858f);
    private static readonly Vector3 CrossWind = new(-SeaWind.Z, 0f, SeaWind.X);
    private readonly float[][] _wind = AllocateFaces(), _gust = AllocateFaces();
    private readonly LanternFlowDomain _domain;
    public readonly float[][] Velocity = AllocateFaces();

    public LanternAirflow(LanternFlowDomain domain)
    {
        _domain = domain;
        for (int z = 0; z <= LanternFlowDomain.Depth; z++)
        for (int y = 0; y <= LanternFlowDomain.Height; y++)
        for (int x = 0; x <= LanternFlowDomain.Width; x++)
            SetWind(x, y, z);
        Project(_wind);
        Project(_gust);
    }

    private static float[][] AllocateFaces() => new[] {
        new float[LanternFlowDomain.Volume], new float[LanternFlowDomain.Volume], new float[LanternFlowDomain.Volume] };

    private void SetWind(int x, int y, int z)
    {
        int i = LanternFlowDomain.Index(x,y,z);
        Vector3 p = LanternFlowDomain.Position(x,y,z);
        // A vertically sheared gust exchanges air through the single open bay.
        float shear = MathF.Sin((p.Y - LanternFlowDomain.Centre.Y) * 0.9f);
        Vector3 gust = CrossWind * shear + Vector3.Up * (0.28f * MathF.Sin(p.X * 0.8f + p.Z * 0.4f));
        for (int a = 0; a < _wind.Length; a++)
        {
            if (!_domain.FaceOpen[a][i]) continue;
            _wind[a][i] = SeaWind[a];
            _gust[a][i] = gust[a];
        }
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

    public void SetWeather(float seconds, Vector2 weather)
    {
        float speed = Mathf.Lerp(FairSpeed, SquallSpeed, weather.X) * Mathf.Lerp(1.0f, CalmSpeedRatio, weather.Y);
        float gust = GustAmplitude * MathF.Sin(seconds * 0.57f) + 0.22f * MathF.Sin(seconds * 1.13f);
        // Pressure projection is linear with fixed walls. Reusing projected basis flows avoids solving Poisson every tick.
        for (int a = 0; a < Velocity.Length; a++)
        for (int i = 0; i < Velocity[a].Length; i++)
            Velocity[a][i] = speed * (_wind[a][i] + _gust[a][i] * gust);
    }
}
