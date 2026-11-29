using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Reason = CrestFronts.ResetReason;

public partial class CrestFrontTest : AsyncSceneTest
{
    private const float FrameS = 1.0f / 30.0f;
    private const int FrameCount = 180;
    private const float SeekS = 15.0f;
    private const float CameraCutM = 180.0f;
    private const float StormRate = 20.0f;
    private const int SlowRenderFps = 20;
    private const float SurveyPoseTolerance = 0.00001f;
    private readonly Camera3D _camera = new() { Position = new Vector3(-72, 5, 12) };
    private readonly FftSea _fft = new();
    private CrestFronts _fronts;
    private ShaderMaterial _water;
    private float _maxGrowth, _maxLateral, _peakCoverage;
    private int _maxCount;
    private readonly Dictionary<int, (Vector2 Position, float HalfLength)> _births = new();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Crest geometry and mask readback require a graphics device.");
        await CheckOutlyingTip();
        var continuity = SetupSurvey();
        int checkedCorrections = 0;
        for (int frame = 1; frame <= FrameCount; frame++)
        {
            Advance(frame * FrameS);
            checkedCorrections += CheckSurveyCorrection(continuity, frame * FrameS);
            if (frame == 1) ExpectReason(Reason.FirstObservation);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            ReadFronts(frame % 20 == 0);
        }
        GD.Print($"Crest fronts: concurrent={_maxCount}, growth={_maxGrowth:F2} m, lateral={_maxLateral:F2} m, mask={_peakCoverage:F3}");
        if (_maxCount < 3 || _maxGrowth < 1.0f || _maxLateral < 0.30f || _peakCoverage < 0.35f)
            throw new InvalidOperationException("Real FFT crests must propagate along part of a ridge and write their foam/spindrift source.");
        if (checkedCorrections == 0) throw new InvalidOperationException("No live crest crossed a survey correction.");
        GD.Print($"Crest survey continuity: {checkedCorrections} live tips held their pose and strength across correction updates.");
        await CheckTimeAndVisibility();
        Quit();
    }

    private async Task CheckOutlyingTip()
    {
        var field = new CrestFrontField();
        Vector2 eye = new(4, -2);
        Vector2 tip = eye + new Vector2(-68, 12.4f);
        field.Begin(eye, tip);
        field.Stamp(new(tip, Vector2.Down, 0.38f, 1.1f, 0.9f, 0, 0, 1));
        var domain = field.Publish(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var mask = field.Texture.GetImage();
        var center = new Vector2(domain.X, domain.Y);
        var pixel = (Vector2I)(((tip - center) * domain.Z + Vector2.One * 0.5f) * mask.GetWidth()).Floor();
        if (!new Rect2I(Vector2I.Zero, mask.GetSize()).HasPoint(pixel) || mask.GetPixelv(pixel).R <= 0)
            throw new InvalidOperationException("The last tracked crest drifted outside its published foam mask.");
    }

    private CrestFrontTracker SetupSurvey()
    {
        var bed = CoastTestSurvey.Load();
        _fronts = GD.Load<PackedScene>("res://world/weather/crest_fronts.tscn").Instantiate<CrestFronts>();
        _water = (ShaderMaterial)GD.Load<ShaderMaterial>("res://world/weather/swell_spectrum.tres").Duplicate();
        var wind = ((Vector2)_water.GetShaderParameter("ocean_wind")).Normalized();
        Root.AddChild(_camera);
        Root.AddChild(_fft);
        Root.AddChild(_fronts);
        _fft.Setup(wind);
        _water.SetShaderParameter("squall", 1.0f);
        _water.SetShaderParameter("coastal_bed", bed.Texture);
        _fronts.Setup(wind, 0.8f, _water, bed);
        return new CrestFrontTracker(wind, 0.8f, bed, null, static _ => false);
    }

    private int CheckSurveyCorrection(CrestFrontTracker tracker, float clock)
    {
        const float Storm = 1.0f;
        Span<CrestSegment> prior = stackalloc CrestSegment[CrestFrontTracker.Capacity];
        for (int i = 0; i < prior.Length; i++)
            tracker.TrySegment(i, clock, Storm, 1f, out prior[i]);
        tracker.Survey(new Vector2(_camera.Position.X, _camera.Position.Z), clock, FftSea.NominalStormScale, Storm, _fft);
        if (tracker.LastSurveyWork.X == 0) return 0;
        int checkedTips = 0;
        for (int i = 0; i < prior.Length; i++)
        {
            var before = prior[i];
            if (before.Strength <= 0f || !tracker.TrySegment(i, clock, Storm, 1f, out var after) || before.Seed != after.Seed) continue;
            if (before.Center.DistanceTo(after.Center) > SurveyPoseTolerance || before.Normal.DistanceTo(after.Normal) > SurveyPoseTolerance ||
                Mathf.Abs(before.Strength - after.Strength) > SurveyPoseTolerance)
                throw new InvalidOperationException($"Tip {before.Seed} jumped on a survey at wave time {clock:F3} s.");
            checkedTips++;
        }
        return checkedTips;
    }

    private void Advance(float clock, CrestFronts.ClockChange change = CrestFronts.ClockChange.Continuous)
    {
        _fft.UpdateField(clock, Vector2.Right, FftSea.NominalStormScale);
        _fft.BindTo(_water);
        _water.SetShaderParameter("wave_clock", clock);
        _water.SetShaderParameter("wave_scale", FftSea.NominalStormScale);
        _fronts.UpdateFronts(_camera, clock, Vector2.Right, FftSea.NominalStormScale, _fft, _water, change);
    }

    private void ReadFronts(bool readField)
    {
        var mesh = _fronts.Multimesh;
        _maxCount = Math.Max(_maxCount, mesh.VisibleInstanceCount);
        using var image = readField ? ((Texture2D)_water.GetShaderParameter("crest_front_field")).GetImage() : null;
        for (int index = 0; index < mesh.VisibleInstanceCount; index++)
        {
            Color eventData = mesh.GetInstanceCustomData(index);
            var frame = mesh.GetInstanceTransform(index);
            if (frame.Basis.X.Length() > CrestSegment.MaximumRollingHalfLengthM + Mathf.Epsilon)
                throw new InvalidOperationException("Spent whitewater must not keep overturning along the entire spent ridge.");
            var center = new Vector2(frame.Origin.X, frame.Origin.Z);
            int id = Mathf.RoundToInt(eventData.B * 65536);
            _births.TryAdd(id, (center, frame.Basis.X.Length()));
            var first = _births[id];
            _maxGrowth = Mathf.Max(_maxGrowth, frame.Basis.X.Length() - first.HalfLength);
            _maxLateral = Mathf.Max(_maxLateral, Mathf.Abs((center - first.Position).Dot(new Vector2(frame.Basis.X.X, frame.Basis.X.Z).Normalized())));
            if (readField) ReadSource(image, center);
        }
    }

    private void ReadSource(Image image, Vector2 center)
    {
        Vector4 domain = (Vector4)_water.GetShaderParameter("crest_front_domain");
        Vector2 uv = (center - new Vector2(domain.X, domain.Y)) * domain.Z + Vector2.One * 0.5f;
        Vector2I pixel = ((Vector2I)(uv * image.GetWidth()).Floor()).Clamp(Vector2I.Zero, image.GetSize() - Vector2I.One);
        _peakCoverage = Mathf.Max(_peakCoverage, image.GetPixelv(pixel).R);
    }

    private Vector4 Domain => (Vector4)_water.GetShaderParameter("crest_front_domain");

    private void RequireLive(ref float clock)
    {
        for (int i = 0; i < FrameCount && (_fronts.Multimesh.VisibleInstanceCount == 0 || Domain.W < 0.99f); i++)
            Advance(clock += FrameS);
        if (_fronts.Multimesh.VisibleInstanceCount == 0 || Domain.W < 0.99f)
            throw new InvalidOperationException("The reset case must start with a mature visible front.");
    }

    private void ExpectReason(Reason reason)
    {
        if (_fronts.LastResetReason != reason)
            throw new InvalidOperationException($"Expected {reason}, observed {_fronts.LastResetReason}.");
    }

    private void ExpectEmpty(Reason reason)
    {
        ExpectReason(reason);
        if (_fronts.Multimesh.VisibleInstanceCount != 0 || Domain.W != 0 || !Domain.IsFinite())
            throw new InvalidOperationException($"{reason} retained visible crests or mask coverage.");
        GD.Print($"CREST_TRANSITION {reason} visible=0");
    }

    private async Task CheckTimeAndVisibility()
    {
        float clock = FrameCount * FrameS;
        RequireLive(ref clock);
        await CheckFrozen(clock);
        CheckFast(ref clock);
        RequireLive(ref clock);
        Advance(clock += SeekS, CrestFronts.ClockChange.Seek);
        ExpectEmpty(Reason.Seek);
        RequireLive(ref clock);
        Advance(clock -= SeekS);
        ExpectEmpty(Reason.Rewind);
        RequireLive(ref clock);
        var oldEye = _camera.Position;
        _camera.Position += Vector3.Left * CameraCutM;
        Advance(clock);
        ExpectEmpty(Reason.ObserverMoved);
        _camera.Position = oldEye;
        Advance(clock);
        ExpectEmpty(Reason.ObserverMoved);
        await CheckSuspension(clock);
    }

    private async Task CheckSuspension(float clock)
    {
        RequireLive(ref clock);
        _fronts.UpdateFronts(_camera, clock, Vector2.Down, 0.009f, _fft, _water);
        ExpectEmpty(Reason.Calm);
        byte[] mask = await ReadMask();
        if (Array.Exists(mask, value => value != 0))
            throw new InvalidOperationException("A calm reset left active crest coverage.");
        Advance(clock += FrameS);
        ExpectEmpty(Reason.Resumed);
        RequireLive(ref clock);
        _fronts.UpdateFronts(null, clock, Vector2.Right, FftSea.NominalStormScale, _fft, _water);
        ExpectEmpty(Reason.NoObserver);
        Advance(clock);
        ExpectEmpty(Reason.Resumed);
        RequireLive(ref clock);
        _camera.Position += Vector3.Up * CameraCutM;
        Advance(clock);
        ExpectEmpty(Reason.Aerial);
    }

    private async Task<byte[]> ReadMask()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = ((Texture2D)_water.GetShaderParameter("crest_front_field")).GetImage();
        return image.GetData();
    }

    private async Task CheckFrozen(float clock)
    {
        var mesh = _fronts.Multimesh;
        var before = new (Transform3D, Color)[mesh.VisibleInstanceCount];
        for (int i = 0; i < before.Length; i++) before[i] = (mesh.GetInstanceTransform(i), mesh.GetInstanceCustomData(i));
        var domain = Domain;
        byte[] mask = await ReadMask();
        Advance(clock);
        ExpectReason(Reason.None);
        byte[] frozen = await ReadMask();
        if (domain != Domain || mesh.VisibleInstanceCount != before.Length || !mask.AsSpan().SequenceEqual(frozen))
            throw new InvalidOperationException("Paused crest field changed.");
        for (int i = 0; i < before.Length; i++)
            if (before[i] != (mesh.GetInstanceTransform(i), mesh.GetInstanceCustomData(i)))
                throw new InvalidOperationException("Paused crest geometry changed.");
        GD.Print("CREST_TRANSITION paused field, identity and geometry exact");
    }

    private void CheckFast(ref float clock)
    {
        foreach (float step in new[] { FrameS, StormRate / SlowRenderFps, StormRate / SlowRenderFps, SeekS, FrameS })
        {
            Advance(clock += step);
            ExpectReason(Reason.None);
            var mesh = _fronts.Multimesh;
            if (Domain.W < 0.99f || !Domain.IsFinite() || mesh.VisibleInstanceCount > CrestFrontTracker.Capacity)
                throw new InvalidOperationException("Long continuous steps lost coverage or exceeded the event budget.");
            for (int i = 0; i < mesh.VisibleInstanceCount; i++)
            {
                var frame = mesh.GetInstanceTransform(i);
                if (!frame.IsFinite() || frame.Basis.X.Length() > CrestSegment.MaximumRollingHalfLengthM + Mathf.Epsilon)
                    throw new InvalidOperationException("Unbounded crest on a continuous step.");
            }
        }
        GD.Print("CREST_TRANSITION continuous 1x/20x, including a 15-wave-second hitch");
    }
}
