using Godot;
using System;
using System.Linq;

public partial class IslandVisit : Node3D
{
    internal const OilPaintProfile.Preset DefaultPaintPreset = OilPaintProfile.Preset.ProjectDefault;
    [Export] public Compositor BaseCompositor { get; set; }
    public WatchStation Station { get; private set; }
    public OilPaintProfile PaintProfile { get; } = new();
    internal float ComparisonDivider { get; set; } = 0.5f;
    internal bool ComparingPaint { get; set; }
    internal int PaintPreset { get; set; } = (int)DefaultPaintPreset;
    internal OilPaintEffect Paint { get; private set; }
    private ShaderMaterial _finish;

    public override void _Ready()
    {
        Station = GetNode<WatchStation>("WatchStation");
        _finish = GetNode<ColorRect>("PaintFinish/ShadowGrain").Material as ShaderMaterial
            ?? throw new InvalidOperationException("The visit needs a color grading material.");
        ArgumentNullException.ThrowIfNull(BaseCompositor);
        BaseCompositor = Station.Ocean.WithClouds(BaseCompositor);
        Paint = BaseCompositor.CompositorEffects.OfType<OilPaintEffect>().Single();
        Station.Ocean.BindOffshorePaint(Paint);
        var observer = new StormObserver();
        AddChild(observer);
        observer.Bind(Station, Paint);
        PaintProfile.ApplyPreset(DefaultPaintPreset);
        ApplyPaint();
    }

    internal void ApplyPaint() => Paint.Apply(PaintProfile, ComparingPaint ? ComparisonDivider : 0);
    internal bool ValueStudy => _finish.GetShaderParameter("value_study").AsBool();
    public void SetValueStudy(bool enabled) => _finish.SetShaderParameter("value_study", enabled);

    public override void _ExitTree() => Paint?.ReleaseOnRenderThread();
}
