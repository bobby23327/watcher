using Godot;

internal partial class NarrativeOverlay
{
    private const int CaptionInkForm = 0;
    private const int DiscoveryInkForm = 2;
    private const int RadioSignalMark = 8;
    private const float StableSignalDisturbance = 0.28f;
    private static readonly StringName FormUniform = new("form");
    private static readonly StringName OpacityUniform = new("ink_opacity");
    private static readonly StringName RevealUniform = new("reveal_progress");
    private static readonly StringName PhaseUniform = new("phase");
    private static readonly StringName FlowUniform = new("flow_direction");
    private static readonly StringName EdgeDepthUniform = new("edge_depth");
    private static readonly StringName DisturbanceUniform = new("signal_disturbance");
    private static readonly StringName MarkUniform = new("mark");
    private static readonly StringName SizePixelsUniform = new("size_pixels");
    private static readonly StringName ActiveUniform = new("active");
    private static readonly StringName IntegrityUniform = new("integrity");
    private static readonly StringName VoltageSagUniform = new("voltage_sag");

    private ShaderMaterial _captionMaterial, _edgeMaterial, _signalMaterial;

    private void BindMaterials(ShaderMaterial ink, Shader brass)
    {
        _captionMaterial = (ShaderMaterial)ink.Duplicate();
        _edgeMaterial = (ShaderMaterial)ink.Duplicate();
        _signalMaterial = new ShaderMaterial { Shader = brass };
        _captionMaterial.SetShaderParameter(FormUniform, CaptionInkForm);
        _edgeMaterial.SetShaderParameter(FormUniform, DiscoveryInkForm);
        _edgeMaterial.SetShaderParameter(EdgeDepthUniform, EdgeDepth);
        _signalMaterial.SetShaderParameter(MarkUniform, RadioSignalMark);
        _signalMaterial.SetShaderParameter(ActiveUniform, true);
        _ink.Material = _captionMaterial;
        _discoveryEdge.Material = _edgeMaterial;
        _signal.Material = _signalMaterial;
    }

    private void UpdateWeatherUniforms()
    {
        Vector2 direction = _motion && _wind != Vector2.Zero ? _wind.Normalized() : Vector2.Right;
        _captionMaterial.SetShaderParameter(FlowUniform, direction);
        if (_shown == Content.Note)
        {
            _edgeMaterial.SetShaderParameter(FlowUniform, direction);
            _captionMaterial.SetShaderParameter(DisturbanceUniform, 0f);
            return;
        }
        _signalMaterial.SetShaderParameter(VoltageSagUniform, _motion ? _voltageSag : 0f);
        UpdateSignalUniforms();
    }

    private void UpdateSignalUniforms()
    {
        float disturbance = _motion ? (1f - _integrity) * (_stableText ? StableSignalDisturbance : 1f) : 0f;
        _captionMaterial.SetShaderParameter(DisturbanceUniform, disturbance);
        _signalMaterial.SetShaderParameter(IntegrityUniform, _integrity);
    }

    private void UpdateInk()
    {
        float reveal = _motion ? Mathf.SmoothStep(0f, RevealSeconds, _timeVisible) : 1f;
        if (_shown == Content.Note)
        {
            if (_motion) reveal *= Mathf.SmoothStep(0f, NoteRecedeSeconds, _noteRemaining);
            WriteInk(_edgeMaterial, reveal, _inkOpacity);
        }
        WriteInk(_captionMaterial, reveal, _inkOpacity);
        UpdateTextDrift();
    }

    private void WriteInk(ShaderMaterial material, float reveal, float opacity)
    {
        material.SetShaderParameter(PhaseUniform, _phase);
        material.SetShaderParameter(RevealUniform, reveal);
        material.SetShaderParameter(OpacityUniform, opacity);
    }

    private void UpdateTextDrift()
    {
        float drift = _shown == Content.Caption && _motion && !_stableText
            ? Mathf.Sin(_timeVisible * CaptionDriftRate) * CaptionDriftPixels * (1f - _integrity)
            : 0f;
        _body.Position = _bodyOrigin + new Vector2(drift, 0f);
    }
}
