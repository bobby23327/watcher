using Godot;
using System;

/// <summary>Advects voyage whitecaps in an integer grid fixed to the island's chart frame.</summary>
[Tool]
public partial class OffshoreFoam : Node
{
    internal const int Side = 192;
    internal const float CellMeters = 1.25f;
    internal const float WidthMeters = Side * CellMeters;
    private const float TickSeconds = 1f / FftSea.SnapshotHz;
    private static readonly StringName Domain = "offshore_foam_domain", History = "offshore_foam_history";
    private static readonly StringName Previous = "previous_foam", PreviousDomain = "previous_domain", Step = "step_seconds";
    private static readonly StringName[] VoyageInputs = ["voyage_open_water", "voyage_shelf_domain", "voyage_shelf_axes",
        "voyage_shelf", "squall", "anomaly", "wave_clock", "ocean_wind", "foam_drift_heading"];
    private readonly SubViewport[] _fields = new SubViewport[2];
    private readonly ShaderMaterial[] _passes = new ShaderMaterial[2];
    private ShaderMaterial _water;
    private Vector4 _domain;
    private float _elapsed, _cadence;
    private ulong _lastUpdateFrame = ulong.MaxValue;
    private int _latest;

    public override void _Ready()
    {
        _water = (ShaderMaterial)GetParent<Ocean>().MaterialOverride;
        var shader = GD.Load<Shader>("res://world/weather/offshore_foam_transport.gdshader")
            ?? throw new InvalidOperationException("The offshore foam transport shader is missing.");
        for (int index = 0; index < _fields.Length; index++)
        {
            _fields[index] = FoamTransport.CreateField(new(Side, Side), shader, out _passes[index]);
            AddChild(_fields[index]);
        }
    }

    internal void Advance(Vector2 eye, float seconds, float frameSeconds)
    {
        var center = (eye / CellMeters).Round() * CellMeters;
        var offset = (center - new Vector2(_domain.X, _domain.Y)).Abs();
        if (_domain.W > 0f && Mathf.Max(offset.X, offset.Y) >= WidthMeters)
            ResetHistory();
        if (seconds <= 0f) return;
        if (frameSeconds > FoamTransport.MaxStepSeconds)
        {
            ResetHistory();
            return;
        }
        _elapsed += seconds;
        _cadence += seconds;
        ulong frame = Engine.GetProcessFrames();
        if (_cadence < TickSeconds || frame == _lastUpdateFrame) return;
        Publish(new Vector4(center.X, center.Y, 1f / WidthMeters, 1f), _elapsed);
        _cadence %= TickSeconds;
        _elapsed = 0f;
        _lastUpdateFrame = frame;
    }

    private void Publish(Vector4 domain, float seconds)
    {
        int next = 1 - _latest;
        var pass = _passes[next];
        _passes[_latest].SetShaderParameter(Previous, default(Variant));
        using Variant source = _domain.W > 0f ? _fields[_latest].GetTexture() : default(Variant);
        pass.SetShaderParameter(Previous, source);
        pass.SetShaderParameter(PreviousDomain, _domain);
        pass.SetShaderParameter(Domain, domain);
        pass.SetShaderParameter(Step, seconds);
        FoamTransport.SyncSurface(_water, pass);
        foreach (var parameter in VoyageInputs)
        {
            using var value = _water.GetShaderParameter(parameter);
            pass.SetShaderParameter(parameter, value);
        }
        _fields[next].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _water.SetShaderParameter(History, _fields[next].GetTexture());
        _water.SetShaderParameter(Domain, domain);
        _domain = domain;
        _latest = next;
    }

    internal void ResetHistory()
    {
        _elapsed = _cadence = 0f;
        if (_domain.W == 0f) return;
        _domain = Vector4.Zero;
        _fields[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _passes[_latest].SetShaderParameter(Previous, default(Variant));
        _water.SetShaderParameter(History, default(Variant));
        _water.SetShaderParameter(Domain, _domain);
    }
}
