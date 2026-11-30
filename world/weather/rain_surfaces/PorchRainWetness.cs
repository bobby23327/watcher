using Godot;
using System;

internal sealed class PorchRainWetness : IDisposable
{
    internal const int Side = 16;
    internal const float SiteSpacingMeters = 0.25f;
    private const float SpanMeters = Side * SiteSpacingMeters;
    private const float UpstreamOriginClearanceMeters = 0.025f;
    private const int Channels = 2;
    private static readonly Vector2 Mapping = new(1f / SpanMeters, SiteSpacingMeters / SpanMeters);
    private readonly Marker3D _origin;
    private readonly PorchRainCover _cover;
    private readonly PorchRainMaterials _materials;
    private readonly RainWater[] _water = new RainWater[Side * Side];
    private readonly byte[] _pixels = new byte[Side * Side * Channels];
    private readonly Image _image;
    private readonly ImageTexture _texture;
    private double _lastStep;

    internal ReadOnlySpan<byte> PackedState => _pixels;

    internal PorchRainWetness(WindowTowerSite site, MeshInstance3D paving, double playbackSeconds,
        Action<MeshInstance3D, int?, Material> replaceFinish)
    {
        _origin = site.PorchRainOrigin ?? throw new InvalidOperationException("WATCH porch wetness needs a surveyed origin.");
        _lastStep = playbackSeconds;
        _cover = new PorchRainCover(site, WorldFromPatch().Inverse());
        _materials = new PorchRainMaterials(site, paving, replaceFinish);
        for (int index = 0; index < _water.Length; index++) _water[index] = new RainWater();
        _image = Image.CreateFromData(Side, Side, false, Image.Format.Rg8, _pixels);
        _texture = ImageTexture.CreateFromImage(_image);
    }

    internal void Advance(double playbackSeconds, float interval, Func<Vector3, AirConditions> sampleAt)
    {
        var worldFromPatch = WorldFromPatch();
        _materials.Refresh(_texture, worldFromPatch.Inverse(), Mapping);
        if (playbackSeconds < _lastStep) _lastStep = playbackSeconds;
        double elapsed = playbackSeconds - _lastStep;
        if (elapsed < interval) return;
        Integrate((float)elapsed, worldFromPatch, sampleAt);
        _lastStep = playbackSeconds;
    }

    private void Integrate(float seconds, Transform3D worldFromPatch, Func<Vector3, AirConditions> sampleAt)
    {
        var cover = _cover.Capture(worldFromPatch);
        var directions = worldFromPatch.Basis.Transposed();
        bool changed = false;
        for (int i = 0; i < _water.Length; i++)
        {
            var site = SiteAt(i);
            var air = sampleAt(worldFromPatch * site);
            _water[i].Advance(Delivered(air, site, directions, cover), seconds);
            changed |= Store(i * Channels, _water[i].Ground);
            changed |= Store(i * Channels + 1, _water[i].Pool);
        }
        if (!changed) return;
        _image.SetData(Side, Side, false, Image.Format.Rg8, _pixels);
        _texture.Update(_image);
    }

    private Transform3D WorldFromPatch()
    {
        var frame = _origin.GlobalTransform;
        if (!frame.IsFinite() || frame.Basis.Determinant() <= 0f || !frame.Basis.Y.Normalized().IsEqualApprox(Vector3.Up))
            throw new InvalidOperationException("WATCH porch wetness requires an upright station frame.");
        return frame.Orthonormalized();
    }

    private static AirConditions Delivered(AirConditions air, Vector3 site, Basis patchFromWorld, PorchRainCover.Query cover)
    {
        if (air.RainRate <= 0f) return air;
        var velocity = air.Velocity;
        var upstream = patchFromWorld * new Vector3(-velocity.X, Weather.RainFallSpeed, -velocity.Y);
        return cover.Blocks(site, upstream) ? new(air.WindFromDegrees, air.WindSpeed, 0f) : air;
    }

    private static Vector3 SiteAt(int index)
    {
        const float first = -SpanMeters * 0.5f + SiteSpacingMeters * 0.5f;
        return new(first + index % Side * SiteSpacingMeters, UpstreamOriginClearanceMeters,
            first + index / Side * SiteSpacingMeters);
    }

    private bool Store(int channel, float saturation)
    {
        byte next = (byte)Mathf.RoundToInt(saturation * byte.MaxValue);
        if (_pixels[channel] == next) return false;
        _pixels[channel] = next;
        return true;
    }

    internal void Resume(double playbackSeconds) => _lastStep = playbackSeconds;
    internal void Suspend() => _materials.Disconnect();

    public void Dispose()
    {
        Suspend();
        _texture.Dispose();
        _image.Dispose();
        _cover.Dispose();
    }
}
