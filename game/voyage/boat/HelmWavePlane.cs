using Godot;
using System;
using System.Runtime.InteropServices;

internal delegate void HelmPlaneDepthSampler(ReadOnlySpan<Vector3> points, Span<float> depths);

internal sealed class HelmWavePlane : IDisposable
{
    internal const int Columns = 16;
    internal const int Rows = 9;
    private const float CoverageFadeMeters = 0.012f;
    private readonly Vector3[] _points = new Vector3[Columns * Rows];
    private readonly byte[] _depths = new byte[Columns * Rows * sizeof(float)];
    private readonly Image _image = Image.CreateEmpty(Columns, Rows, false, Image.Format.Rf);
    private ImageTexture _texture;

    internal readonly record struct Contact(float Coverage, Vector2 Centre, float Shallowest, float Deepest);
    internal ImageTexture Texture => _texture ??= ImageTexture.CreateFromImage(_image);

    internal Contact Sample(Camera3D camera, Vector2 size, HelmPlaneDepthSampler sample)
    {
        float plane = camera.Near;
        var origin = camera.ProjectPosition(Vector2.Zero, plane);
        var across = camera.ProjectPosition(new(size.X, 0), plane) - origin;
        var down = camera.ProjectPosition(new(0, size.Y), plane) - origin;
        for (int y = 0; y < Rows; y++)
        for (int x = 0; x < Columns; x++)
        {
            Vector2 uv = Uv(x, y);
            _points[y * Columns + x] = origin + across * uv.X + down * uv.Y;
        }

        Span<float> depths = MemoryMarshal.Cast<byte, float>(_depths);
        sample(_points, depths);
        Contact contact = Measure(depths);
        _image.SetData(Columns, Rows, false, Image.Format.Rf, _depths);
        Texture.Update(_image);
        return contact;
    }

    private static Vector2 Uv(int x, int y) => new((float)x / (Columns - 1), (float)y / (Rows - 1));

    private static Contact Measure(ReadOnlySpan<float> depths)
    {
        Vector2 moment = Vector2.Zero;
        float coverage = 0, shallowest = float.PositiveInfinity, deepest = float.NegativeInfinity;
        for (int y = 0; y < Rows; y++)
        for (int x = 0; x < Columns; x++)
        {
            float depth = depths[y * Columns + x];
            if (!float.IsFinite(depth)) throw new InvalidOperationException("Helm plane depths must be finite.");
            float weight = EdgeWeight(x, Columns) * EdgeWeight(y, Rows);
            float covered = weight * Mathf.SmoothStep(-CoverageFadeMeters, CoverageFadeMeters, depth);
            coverage += covered;
            moment += covered * Uv(x, y);
            shallowest = Mathf.Min(shallowest, depth);
            deepest = Mathf.Max(deepest, depth);
        }
        var centre = coverage > 0 ? moment / coverage : Vector2.One * 0.5f;
        return new(Mathf.Clamp(coverage / ((Columns - 1) * (Rows - 1)), 0, 1), centre, shallowest, deepest);
    }

    private static float EdgeWeight(int index, int length) => index == 0 || index == length - 1 ? 0.5f : 1f;

    public void Dispose()
    {
        _texture?.Dispose();
        _image.Dispose();
    }
}
