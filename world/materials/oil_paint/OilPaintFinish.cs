using Godot;
using System;

internal enum OilPaintHighlightSource
{
    Disabled,
    FineLuminance,
    OpaqueSpecularAndFineLuminance,
}

internal readonly record struct OilPaintFinishParameters(
    bool AnchorTexture, OilPaintHighlightSource Highlights, float NightAdaptation, bool PigmentGlaze);

internal readonly record struct OilPaintBrushTransition(int Radius, float ReferenceRadius, float Start, float End)
{
    internal bool Enabled => End > 0;
}

public partial class OilPaintEffect
{
    public enum FinishMode
    {
        Classic,
        Maritime,
        MaritimeGlaze,
    }

    private static readonly float FullNightSine = Mathf.Sin(Mathf.DegToRad(-15f));
    private static readonly float TwilightSine = Mathf.Sin(Mathf.DegToRad(-4f));
    private static readonly StringName ForwardClustered = "forward_clustered";
    private static readonly StringName Specular = "specular";
    private FinishMode _finish;
    private bool _protectOpaqueSpecular;
    private float _solarAltitudeSine = 1f;

    [Export]
    public FinishMode Finish
    {
        get { lock (_settingsLock) return _finish; }
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            bool requestSpecular;
            lock (_settingsLock)
            {
                if (_finish == value) return;
                _finish = value;
                requestSpecular = _protectOpaqueSpecular && _finish != FinishMode.Classic;
            }
            NeedsSeparateSpecular = requestSpecular;
        }
    }

    [Export]
    public bool ProtectOpaqueSpecular
    {
        get { lock (_settingsLock) return _protectOpaqueSpecular; }
        set
        {
            bool requestSpecular;
            lock (_settingsLock)
            {
                if (_protectOpaqueSpecular == value) return;
                _protectOpaqueSpecular = value;
                requestSpecular = _protectOpaqueSpecular && _finish != FinishMode.Classic;
            }
            NeedsSeparateSpecular = requestSpecular;
        }
    }

    internal void SetSolarAltitude(float sine)
    {
        if (!float.IsFinite(sine) || sine is < -1f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(sine));
        lock (_settingsLock) _solarAltitudeSine = sine;
    }

    private OilPaintFinishParameters FinishConstants()
    {
        if (_finish == FinishMode.Classic) return default;
        float night = 1f - Mathf.SmoothStep(FullNightSine, TwilightSine, _solarAltitudeSine);
        var highlights = _protectOpaqueSpecular ? OilPaintHighlightSource.OpaqueSpecularAndFineLuminance
            : OilPaintHighlightSource.FineLuminance;
        return new(AnchorTexture: true, Highlights: highlights, NightAdaptation: night,
            PigmentGlaze: _finish == FinishMode.MaritimeGlaze);
    }

    private Rid BindFinishForView(RenderSceneBuffersRD buffers, int view, OilPaintFinishParameters finish, OilPaintBrushTransition brush)
    {
        Rid specular = default;
        if (finish.Highlights == OilPaintHighlightSource.OpaqueSpecularAndFineLuminance)
        {
            if (buffers.HasTexture(ForwardClustered, Specular))
                specular = buffers.GetTextureSlice(ForwardClustered, Specular, (uint)view, 0, 1, 1);
            if (!specular.IsValid)
                finish = finish with { Highlights = OilPaintHighlightSource.FineLuminance };
        }
        _gpu.UploadFinish(finish, brush, new(_frame[^4], _frame[^3], _frame[^2], _frame[^1]));
        return specular;
    }
}
