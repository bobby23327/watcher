using Godot;

// A fully submerged frame is represented by its corner depths, so a stationary dive needs no film pass.
internal sealed class LensHistory
{
    private const float TrailSeconds = 4.2f, SweepSeconds = 0.22f;
    private const float SheetFallHeightsPerSecond = 0.62f;
    private const float BreezeMps = 4, GaleMps = 18, StrongGaleMps = 20;
    private readonly SubViewport[] _targets = new SubViewport[2];
    private readonly ShaderMaterial[] _passes = new ShaderMaterial[2];
    private readonly LensRunoff _drops = new();
    private float _remaining, _sweep;
    internal float DrivingRain { get; set; }
    private float _rainFraction;
    private Vector3 _splash;

    internal void Splash(Vector2 centre, float load)
    {
        _splash = new(centre.X, centre.Y, load);
        _drops.Spray(centre, 8 + Mathf.RoundToInt(4 * load), 0.5f);
    }
    private int _latest;
    private bool _valid;
    internal bool Active => _remaining > 0 || _sweep > 0;
    internal Texture2D Texture => _targets[_latest].GetTexture();

    internal LensHistory(Node owner)
    {
        var shader = GD.Load<Shader>("res://world/weather/submersion/lens_history.gdshader");
        for (int i = 0; i < _targets.Length; i++)
        {
            var target = new SubViewport { Size = new(160, 90), Disable3D = true, UseHdr2D = true,
                TransparentBg = true, GuiDisableInput = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
            var pass = new ShaderMaterial { Shader = shader };
            target.AddChild(new ColorRect { Size = target.Size, Material = pass, MouseFilter = Control.MouseFilterEnum.Ignore });
            owner.AddChild(target);
            _targets[i] = target;
            _passes[i] = pass;
        }
    }

    internal void Clear()
    {
        _remaining = _sweep = 0;
        DrivingRain = _rainFraction = 0;
        _splash = default;
        _valid = false;
        _drops.Reset();
        foreach (var target in _targets) target.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }

    internal bool Step(Vector4 before, Vector4 now, float seconds, bool continuous, LensForces forces)
    {
        float drying = 1 + Mathf.SmoothStep(BreezeMps, GaleMps, forces.WindSpeed) +
            0.8f * Mathf.SmoothStep(GaleMps, StrongGaleMps, forces.WindSpeed);
        bool moved = before != now && continuous;
        UpdateExposure(before, now, seconds, drying, moved);
        if (!Active)
        {
            if (_valid) _drops.Reset();
            _valid = false;
            return false;
        }
        if (seconds == 0 && _valid && !moved) return true;
        _drops.Advance(now, seconds, drying, forces);
        Publish(before, now, seconds, drying, forces);
        return true;
    }

    private void UpdateExposure(Vector4 before, Vector4 now, float seconds, float drying, bool moved)
    {
        var change = now - before;
        bool exit = moved && Max(before) >= 0 && Min(now) < 0 && Min(change) < 0;
        bool entry = moved && Min(before) < 0 && Max(now) >= 0 && Max(change) > 0;
        if (exit) _drops.Release(before, now);
        _remaining = Min(now) >= 0 ? 0 : Mathf.Max(0, _remaining - seconds * drying);
        _sweep = Mathf.Max(0, _sweep - seconds);
        if (exit) _remaining = TrailSeconds;
        if (entry) _sweep = SweepSeconds;
        if (seconds > 0 && Min(now) < 0)
        {
            _rainFraction += seconds * DrivingRain * 35f;
            int count = Mathf.Min(LensRunoff.Capacity, Mathf.FloorToInt(_rainFraction));
            _rainFraction -= Mathf.Floor(_rainFraction);
            if (count > 0) _drops.Spray(new(0.5f, 0.5f), count, 1);
            if (count > 0 || _splash.Z > 0) _remaining = TrailSeconds;
        }
    }

    private void Publish(Vector4 before, Vector4 now, float seconds, float drying, LensForces forces)
    {
        int next = 1 - _latest;
        _passes[_latest].SetShaderParameter("history", default(Variant));
        var pass = _passes[next];
        pass.SetShaderParameter("history", _valid ? Texture : default(Variant));
        pass.SetShaderParameter("valid_history", _valid);
        pass.SetShaderParameter("before_m", before);
        pass.SetShaderParameter("now_m", now);
        pass.SetShaderParameter("delta", seconds);
        pass.SetShaderParameter("dry_step", seconds * drying);
        pass.SetShaderParameter("sheet_step", (forces.Gravity * SheetFallHeightsPerSecond + forces.Shear) / new Vector2(forces.Aspect, 1) * seconds);
        pass.SetShaderParameter("rain_film", DrivingRain);
        pass.SetShaderParameter("splash", _splash);
        _splash = default;
        pass.SetShaderParameter("aspect", forces.Aspect);
        _drops.Bind(pass);
        _targets[next].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _latest = next;
        _valid = true;
    }

    internal static float Max(Vector4 d) => d[(int)d.MaxAxisIndex()];
    internal static float Min(Vector4 d) => d[(int)d.MinAxisIndex()];
}
