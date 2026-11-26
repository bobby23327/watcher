using Godot;
using System;
using System.Linq;

public partial class IslandVisit : Node3D
{
    internal const OilPaintProfile.Preset DefaultPaintPreset = OilPaintProfile.Preset.PaintedForm;
    [Export] public Compositor BaseCompositor { get; set; }
    public WatchStation Station { get; private set; }
    public bool HasSurvey => IsInstanceValid(_tour) && _tour.IsInsideTree();
    public SurveyControls Tour => HasSurvey ? _tour : throw new InvalidOperationException("The survey is not attached.");
    public SurveyCamera Rig => Tour.Rig;
    public FieldDisplay Display => Tour.Display;
    public OilPaintProfile PaintProfile { get; } = new();
    internal float ComparisonDivider { get; set; } = 0.5f;
    internal bool ComparingPaint { get; set; }
    internal int PaintPreset { get; set; } = (int)DefaultPaintPreset;
    internal OilPaintEffect Paint { get; private set; }
    private SurveyControls _tour;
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

    protected void AttachSurvey(SurveyControls controls)
    {
        if (HasSurvey) throw new InvalidOperationException("This visit already has a survey.");
        controls.Bind(this);
        _tour = controls;
        _tour.TreeExiting += DetachSurvey;
    }

    private void DetachSurvey()
    {
        if (_tour == null) return;
        _tour.TreeExiting -= DetachSurvey;
        _tour = null;
        OnSurveyDetached();
    }

    protected virtual void OnSurveyDetached() { }

    public override void _ExitTree()
    {
        DetachSurvey();
        Paint?.ReleaseOnRenderThread();
    }
}
