using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class SpecialSeaBudgetTest : AsyncSceneTest
{
    private Ocean _sea;
    private Ocean _reference;
    private SubViewport _view;
    private ShaderMaterial _material;
    private Vector2 _focus;
    private const int Frames = 36, Warmup = 12, Pairs = 5;

    protected override async Task RunTest()
    {
        var coast = new Node3D();
        Root.AddChild(coast);
        _sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        coast.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.BindWaveBarriers(coast);
        _reference = OceanWaterline.Ocean.Instantiate<Ocean>();
        coast.AddChild(_reference);
        _reference.SetProcess(false);
        _reference.BindWaveBarriers(coast);
        PrepareStorm();
        if (RenderingServer.GetRenderingDevice() != null)
        {
            BuildViewport();
            await CompareGpu();
        }
        CompareCpu();
        _view?.QueueFree();
        coast.QueueFree();
        await ToSignal(coast, Node.SignalName.TreeExited);
        Quit();
    }

    private void PrepareStorm()
    {
        _sea.SetSeaState(Vector2.Right);
        _reference.SetSeaState(Vector2.Right);
        AdvancePair(45);
        if (!_sea.TryStartWave(SpecialWave.CleanupSet, new(-18, 32), out _) ||
            !_sea.TryStartWave(SpecialWave.Clapotis, new(-20, 32), out var wall))
            throw new InvalidOperationException("Missing coastline for storm profiling.");
        AdvancePair(25);
        if (!_sea.TryStartWave(SpecialWave.RogueWave, wall.Position + wall.Direction * 12, out var focus))
            throw new InvalidOperationException("Missing offshore focus.");
        _focus = focus.Position;
        AdvancePair(RogueWave.FocusLeadSeconds);
        if (_sea.SpecialWaves.Mask != 7) throw new InvalidOperationException("The storm comparison requires all three events.");
    }

    private void AdvancePair(float seconds)
    {
        _reference._Process(seconds);
        _sea._Process(seconds);
    }

    private void CompareCpu()
    {
        double[] ordinary = new double[Pairs], active = new double[Pairs], ratios = new double[Pairs];
        for (int i = 0; i < Pairs; i++)
        {
            bool onFirst = i % 2 == 1;
            double first = HeightCost(onFirst ? _sea : _reference);
            double second = HeightCost(onFirst ? _reference : _sea);
            ordinary[i] = onFirst ? second : first;
            active[i] = onFirst ? first : second;
            ratios[i] = active[i] / ordinary[i];
        }
        GD.Print($"Same-phase SampleHeight around the focus, storm {Median(ordinary):F3} us, " +
            $"three events {Median(active):F3} us, paired ratio {Median(ratios):F3}.");
        _sea.ClearSpecialWaves();
        if (_sea.SampleHeight(_focus) != _reference.SampleHeight(_focus))
            throw new InvalidOperationException("The A/B waterline clocks diverged.");
    }

    private double HeightCost(Ocean sea)
    {
        double[] us = new double[3];
        const int Side = 64;
        for (int round = -1; round < us.Length; round++)
        {
            long start = Stopwatch.GetTimestamp();
            float sum = 0;
            for (int z = 0; z < Side; z++)
                for (int x = 0; x < Side; x++)
                    sum += sea.SampleHeight(_focus + new Vector2(2 * x - Side, 2 * z - Side));
            if (round >= 0) us[round] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / (Side * Side);
            if (!float.IsFinite(sum)) throw new InvalidOperationException("Nonfinite storm sample.");
        }
        return Median(us);
    }

    private void BuildViewport()
    {
        _view = new SubViewport { Size = new(960, 540), OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(_view);
        _material = (ShaderMaterial)_sea.MaterialOverride.Duplicate();
        _view.AddChild(new MultiMeshInstance3D { Multimesh = _sea.Multimesh, MaterialOverride = _material, CustomAabb = _sea.CustomAabb });
        var camera = new Camera3D();
        _view.AddChild(camera);
        var target = new Vector3(_focus.X, 0, _focus.Y);
        camera.LookAtFromPosition(target + new Vector3(16, 26, 48), target, Vector3.Up);
        camera.MakeCurrent();
        _view.AddChild(new DirectionalLight3D { Rotation = new(-0.85f, 0.4f, 0) });
        RenderingServer.ViewportSetMeasureRenderTime(_view.GetViewportRid(), true);
    }

    private async Task CompareGpu()
    {
        var on = _material.GetShaderParameter("special_sea_state");
        if ((int)on.AsVector3().X != 7) throw new InvalidOperationException("The measured material has no compound event.");
        double[] ordinary = new double[Pairs], active = new double[Pairs], differences = new double[Pairs];
        byte[] control = null;
        for (int i = 0; i < Pairs; i++)
        {
            bool onFirst = i % 2 == 1;
            double first = await Block(onFirst ? on : Vector3.Zero);
            if (i == 0) control = VisibleSurface();
            double second = await Block(onFirst ? Vector3.Zero : on);
            if (i == 0 && control.AsSpan().SequenceEqual(VisibleSurface()))
                throw new InvalidOperationException("Toggling the compound wave produced identical rendered pixels.");
            ordinary[i] = onFirst ? second : first;
            active[i] = onFirst ? first : second;
            differences[i] = active[i] - ordinary[i];
        }
        GD.Print($"960x540 isolated ocean mesh, {RenderingServer.GetVideoAdapterName()}, storm {Median(ordinary):F3} ms, " +
            $"three events {Median(active):F3} ms, paired GPU delta {Median(differences):F3} ms; pairs [{string.Join(", ", differences)}].");
    }

    private byte[] VisibleSurface()
    {
        if (_view.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame) <= 0)
            throw new InvalidOperationException("The comparison viewport did not draw the sea.");
        using var image = _view.GetTexture().GetImage();
        return image.GetData();
    }

    private async Task<double> Block(Variant state)
    {
        _material.SetShaderParameter("special_sea_state", state);
        double[] times = new double[Frames];
        for (int i = -Warmup; i < Frames; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (i < 0) continue;
            double time = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_view.GetViewportRid());
            if (!(time > 0 && double.IsFinite(time))) throw new InvalidOperationException("Invalid viewport GPU timestamp.");
            times[i] = time;
        }
        return Median(times);
    }

    private static double Median(double[] samples)
    {
        Array.Sort(samples);
        return (samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) * 0.5;
    }
}
