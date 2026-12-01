using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal sealed class VoyageStructureImpactWetness : IDisposable
{
    private const string WeatheringShader = "res://world/voyage/obstacles/structures/structure_weathering.gdshader";
    private const int TextureSide = 72;
    private const float CellMeters = 1.25f;
    private const float TextureMeters = TextureSide * CellMeters;
    private const float KernelRadiusMeters = 2.85f;
    private const float FilmCeilingMarginMeters = 0.95f;
    private const float TidePrecisionMeters = 0.01f;
    private static readonly Vector2 WindowSize = Vector2.One * TextureMeters;
    private static readonly StringName TideParameter = "structure_tide";
    private static readonly StringName WindowParameter = "structure_wet_window";
    private static readonly StringName TextureParameter = "structure_wet_line";
    private static readonly StringName StateParameter = "structure_wet_state";
    private static readonly ConditionalWeakTable<Node3D, Receiver> Receivers = new();
    private readonly byte[] _pixels = new byte[TextureSide * TextureSide * Marshal.SizeOf<Vector4>()];
    private Image _image;
    private ImageTexture _texture;
    private ShaderMaterial _material;
    private Receiver _receiver;
    private Rect2 _window;
    private Vector3 _presentedState = Vector3.Zero;
    private float _ceiling;

    private readonly record struct Surface(MeshInstance3D Mesh, Material Override);

    private sealed class Receiver
    {
        private readonly List<Surface> _surfaces = [];
        private float _tide = float.NaN;
        internal ShaderMaterial Source { get; }

        internal Receiver(Node3D visual)
        {
            foreach (Node child in visual.GetChildren())
            {
                if (child is not MeshInstance3D mesh || mesh.Mesh == null) continue;
                var material = RequireWeathering(mesh);
                Source ??= material;
                if (Source != material)
                    throw new InvalidOperationException($"{visual.Name} needs one shared structure finish.");
                _surfaces.Add(new(mesh, mesh.MaterialOverride));
            }
            if (_surfaces.Count == 0)
                throw new InvalidOperationException($"{visual.Name} needs baked weathering surfaces.");
        }

        private static ShaderMaterial RequireWeathering(MeshInstance3D mesh)
        {
            if (mesh.Transform != Transform3D.Identity || mesh.Mesh.GetSurfaceCount() != 1 ||
                mesh.GetActiveMaterial(0) is not ShaderMaterial material || material.Shader?.ResourcePath != WeatheringShader)
                throw new InvalidOperationException($"{mesh.Name} needs one model-local structure weathering surface.");
            return material;
        }

        internal void SetTide(float tide)
        {
            if (_tide == tide) return;
            _tide = tide;
            foreach (var surface in _surfaces)
                surface.Mesh.SetInstanceShaderParameter(TideParameter, tide);
        }

        internal void SetWetMaterial(ShaderMaterial material)
        {
            foreach (var surface in _surfaces)
                if (GodotObject.IsInstanceValid(surface.Mesh))
                    surface.Mesh.MaterialOverride = material ?? surface.Override;
        }
    }

    internal static void PublishTide(Node3D visual, float seaLevel)
    {
        ArgumentNullException.ThrowIfNull(visual);
        if (!float.IsFinite(seaLevel)) throw new ArgumentOutOfRangeException(nameof(seaLevel));
        Receivers.GetValue(visual, static value => new Receiver(value)).SetTide(Mathf.Snapped(seaLevel, TidePrecisionMeters));
    }

    internal static Rect2 WindowAt(Vector2 centre) =>
        new((centre - 0.5f * WindowSize).Snapped(Vector2.One * CellMeters), WindowSize);

    internal void Bind(Node3D visual)
    {
        Clear();
        _receiver = Receivers.GetValue(visual, static value => new Receiver(value));
        _image ??= Image.CreateEmpty(TextureSide, TextureSide, false, Image.Format.Rgbaf);
        _texture ??= ImageTexture.CreateFromImage(_image);
        _material = (ShaderMaterial)_receiver.Source.Duplicate();
        _material.SetShaderParameter(TextureParameter, _texture);
        _receiver.SetWetMaterial(_material);
    }

    internal void BeginSurvey(Rect2 window)
    {
        _window = window;
        _ceiling = float.NegativeInfinity;
        Array.Clear(_pixels);
    }

    internal void Record(Vector2 contact, float height, float retainedHeight, float rise)
    {
        _ceiling = Mathf.Max(_ceiling, Mathf.Max(height, retainedHeight) + FilmCeilingMarginMeters);
        var position = (contact - _window.Position) / CellMeters - 0.5f * Vector2.One;
        float radius = KernelRadiusMeters / CellMeters;
        int firstX = Mathf.Max(0, Mathf.CeilToInt(position.X - radius));
        int firstZ = Mathf.Max(0, Mathf.CeilToInt(position.Y - radius));
        int lastX = Mathf.Min(TextureSide - 1, Mathf.FloorToInt(position.X + radius));
        int lastZ = Mathf.Min(TextureSide - 1, Mathf.FloorToInt(position.Y + radius));
        var texels = MemoryMarshal.Cast<byte, Vector4>(_pixels);
        var sample = new Vector4(height, retainedHeight, rise, 1f);
        for (int z = firstZ; z <= lastZ; z++)
        for (int x = firstX; x <= lastX; x++)
        {
            float radial = 1f - position.DistanceSquaredTo(new Vector2(x, z)) / (radius * radius);
            if (radial > 0f) texels[z * TextureSide + x] += sample * (radial * radial);
        }
    }

    internal void EndSurvey()
    {
        if (!float.IsFinite(_ceiling)) return;
        _image.SetData(TextureSide, TextureSide, false, Image.Format.Rgbaf, _pixels);
        _texture.Update(_image);
        _material.SetShaderParameter(WindowParameter,
            new Vector4(_window.Position.X, _window.Position.Y, 1f / TextureMeters, 1f / TextureMeters));
    }

    internal void Present(float sampleAge, float strength)
    {
        var state = float.IsFinite(_ceiling) ? new Vector3(sampleAge, strength, _ceiling) : Vector3.Zero;
        if (state == _presentedState) return;
        _presentedState = state;
        _material.SetShaderParameter(StateParameter, state);
    }

    internal void Clear()
    {
        _receiver?.SetWetMaterial(null);
        _receiver = null;
        _material?.Dispose();
        _material = null;
        _presentedState = Vector3.Zero;
    }

    public void Dispose()
    {
        Clear();
        _texture?.Dispose();
        _texture = null;
        _image?.Dispose();
        _image = null;
    }
}
