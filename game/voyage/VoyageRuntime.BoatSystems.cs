using Godot;

internal sealed partial class VoyageRuntime
{
    private const float RimSampleInterval = 1f / 30f;
    private const float VisibleGaugesMeters = 14f;
    private readonly BoatBilge _bilge = new();
    private readonly BoatElectrical _electrical = new();
    private readonly Vector3[] _bilgeProbes = new Vector3[8];
    private readonly float[] _bilgeHeads = new float[8];
    private float _savedBilgeLiters;
    private bool? _savedBilgeAutoPumpActive;
    private float _nextRimSample;
    private float _lastVoltage = 1f;
    private BoatWindscreen _windscreen;
    private BoatBilgeView _bilgeView;
    private BoatCabinReadouts _readouts;
    private LaunchHornAudio _hornAudio;
    private Gulls _voyageGulls;
    private SpotLight3D _instrumentLight;
    private OmniLight3D _cabinLight;
    private float _instrumentEnergy, _cabinEnergy;
    internal float BilgeLiters => _bilge.Liters;
    internal bool BilgePumpRunning => _bilge.PumpRunning;
    internal bool WiperActive => _windscreen != null && _windscreen.Mode != WiperMode.Off;
    internal event System.Action<bool> SearchlightToggled;

    private void PrepareBoatSystems()
    {
        _windscreen = _boat.GetNode<BoatWindscreen>("Deck/Windshield");
        _readouts = _boat.GetNode<BoatCabinReadouts>("Deck/CabinReadouts");
        _instrumentLight = _nightLights.GetNode<SpotLight3D>("InstrumentLight");
        _cabinLight = _nightLights.GetNode<OmniLight3D>("CabinLight");
        _instrumentEnergy = _instrumentLight.LightEnergy;
        // Voltage sag cannot extinguish a powered instrument lamp.
        if (_instrumentEnergy == 0f) _instrumentLight.ShadowEnabled = false;
        _cabinEnergy = _cabinLight.LightEnergy;
        _hornAudio = new LaunchHornAudio { Name = "HornAudio" };
        AddChild(_hornAudio);
        var bus = _station.Coast.Soundscape.AmbienceBus;
        _hornAudio.Bind(_frame, bus);
        _windscreen.BindAudio(_station.Audio);
        _voyageGulls = _station.Ocean.Birds;
        _voyageGulls.BindLaunchPerch(_boat.DeckDevices.BowPerch, () => _boat.VelocityXZ.Length());
        if (_station.Coast.Harbour.GetNodeOrNull<Node3D>("WarningBuoy/FloatingHull") is { } buoy)
            _voyageGulls.BindBuoyPerch(buoy);
        _boat.DeckDevices.HornSounded += OnHornSounded;
        _windscreen.WiperReversed += OnWiperReversed;
        PrepareBilge();
        UpdatePanelLamps();
    }

    private void PrepareBilge()
    {
        var panel = _boat.Panel;
        panel.BilgeEnabled = _boat.UsesSpeedModifier(BoatSpeedModifiers.BilgeWater);
        if (!panel.BilgeEnabled)
        {
            panel.SetLamp(HelmButton.Bilge, false);
            return;
        }
        _bilgeView = _boat.GetNode<BoatBilgeView>("Deck/BilgeView");
        _bilgeView.BindAudio(_station.Audio);
        panel.ManualPump += SetManualPump;
        PrepareRimProbes();
    }

    private void PrepareRimProbes()
    {
        var deck = _boat.DeckProfile;
        for (int i = 0; i < _bilgeProbes.Length / 2; i++)
        {
            float z = Mathf.Lerp(deck.Bow, deck.Stern, (i + .5f) / (_bilgeProbes.Length / 2));
            var side = deck.RimAt(z);
            _bilgeProbes[2 * i] = side;
            _bilgeProbes[2 * i + 1] = side with { X = -side.X };
        }
    }

    private void AdvanceBilge(float delta, bool nearby)
    {
        _nextRimSample -= delta;
        if (_nextRimSample <= 0f || !nearby) ObserveBilgeInlets(nearby);
        if (_bilge.Advance(delta, _bilgeHeads, powered: true)) _electrical.Trigger(BoatElectricalLoad.Bilge);
        _boat.SetBilgeWater(_bilge.Liters);
    }

    private void ObserveBilgeInlets(bool nearby)
    {
        _nextRimSample = RimSampleInterval;
        if (!nearby)
        {
            System.Array.Clear(_bilgeHeads);
            return;
        }
        var pose = _boat.GlobalTransform;
        for (int i = 0; i < _bilgeProbes.Length; i++)
        {
            Vector3 point = pose * _bilgeProbes[i];
            _bilgeHeads[i] = Sea.SampleVoyageHeight(Xz(point)) - point.Y;
        }
    }

    private void AdvanceBoatSystems(float delta, bool nearby)
    {
        _electrical.Advance(delta);
        var pose = _boat.GlobalTransform;
        if (nearby) AdvanceWindscreen(delta, pose);
        else _windscreen.Advance(delta, default, Vector3.Zero, nearby: false);
        _boat.RecordCabinTelemetry(_windscreen.WiperAngleRadians, _electrical.VoltageScale, _bilge.Liters);
        var sample = _boat.Telemetry;
        var worldGravity = pose.Basis * sample.GravityAt(new(-.55f, 1.75f, .12f));
        _boat.DeckDevices.Advance(delta, worldGravity);
        _hornAudio.Advance(delta, _player.EyePosition());
        UpdatePanelLamps();
        PresentVoltage(sample.VoltageScale);
        if (!nearby) return;
        if (_boat.UsesSpeedModifier(BoatSpeedModifiers.BilgeWater))
            _bilgeView.Present(sample.BilgeLiters, _bilge.FlowLitersPerSecond, sample.GravityAt(new(.17f, .6f, 3.115f)));
        if (pose.Origin.DistanceSquaredTo(_player.GlobalPosition) <= VisibleGaugesMeters * VisibleGaugesMeters)
            PresentCabinReadings(delta, pose, sample);
    }

    private void AdvanceWindscreen(float delta, Transform3D pose)
    {
        var at = _windscreen.GlobalPosition;
        var offset = at - pose * _boat.CenterOfMass;
        var velocity = _boat.LinearVelocity + _boat.AngularVelocity.Cross(offset);
        _windscreen.Advance(delta, _station.Ocean.SampleAt(at), velocity, nearby: true);
    }

    private void PresentCabinReadings(float delta, Transform3D pose, BoatTelemetry sample)
    {
        var air = _boatWind;
        var relativeWind = pose.Basis.Transposed() * (new Vector3(air.X, 0f, air.Y) - _boat.LinearVelocity);
        Vector3 binnacleWorld = pose * new Vector3(-0.285f, 1.678f, -0.478f);
        var magnetic = _station.MagneticField.SampleAtWorld(binnacleWorld);
        var reading = new BoatInstrumentReading(-pose.Basis.GetEuler().Y, 0f, sample.SpeedThroughWater,
            sample.EngineRpm, sample.VoltageScale, _boat.Engine.FuelLiters / BoatEngine.TankLiters,
            _boat.Engine.OilTemperatureC, sample.GravityAt(new(-.285f, 1.678f, -.478f)), relativeWind,
            magnetic, pose.Basis.Orthonormalized());
        _readouts.Present(reading, delta);
    }

    private void UpdatePanelLamps()
    {
        var panel = _boat.Panel;
        panel.SetLamp(HelmButton.Engine, _boat.Engine.Mode != BoatEngineMode.Off);
        panel.SetLamp(HelmButton.Wiper, _windscreen.Mode != WiperMode.Off);
        panel.SetLamp(HelmButton.Defrost, _windscreen.Defrost);
        if (panel.BilgeEnabled) panel.SetLamp(HelmButton.Bilge, _bilge.PumpRunning);
        panel.SetAnchorState(CurrentAnchorState());
    }

    private void PresentVoltage(float voltage)
    {
        if (Mathf.IsEqualApprox(voltage, _lastVoltage)) return;
        _lastVoltage = voltage;
        _instrumentLight.LightEnergy = _instrumentEnergy * voltage;
        _cabinLight.LightEnergy = _cabinEnergy * voltage;
        _boat.Panel.SetBacklight(voltage);
    }

    private void OnWiperReversed() => _electrical.Trigger(BoatElectricalLoad.Wiper);
    private void SetManualPump(bool held) => _bilge.Manual = held;

    private void OnHornSounded(Vector3 source)
    {
        _hornAudio.Sound(source, _player.EyePosition());
        _voyageGulls.StartleNearHorn(source);
        foreach (var node in GetTree().GetNodesInGroup(ShoalGulls.GroupName))
            if (node is ShoalGulls colony) colony.StartleNearHorn(source);
    }

    private void OperateBoatSystem(HelmButton key)
    {
        switch (key)
        {
            case HelmButton.Searchlight:
                if (_boat.Panel.Powered) _electrical.Trigger(BoatElectricalLoad.Searchlight);
                SearchlightToggled?.Invoke(_boat.Panel.Powered);
                break;
            case HelmButton.Engine:
                if (_boat.ToggleEngine()) _electrical.Trigger(BoatElectricalLoad.Starter);
                break;
            case HelmButton.Wiper: CycleWiper(); break;
            case HelmButton.Defrost: _windscreen.Defrost = !_windscreen.Defrost; break;
            default: throw new System.ArgumentOutOfRangeException(nameof(key));
        }
        UpdatePanelLamps();
    }

    private void CycleWiper()
    {
        var (mode, notice) = _windscreen.Mode switch
        {
            WiperMode.Off => (WiperMode.Auto, "雨刮  ·  自动"),
            WiperMode.Auto => (WiperMode.Low, "雨刮  ·  低速"),
            WiperMode.Low => (WiperMode.High, "雨刮  ·  高速"),
            WiperMode.High => (WiperMode.Off, "雨刮  ·  关闭"),
            _ => throw new System.InvalidOperationException("Unknown launch wiper mode."),
        };
        _windscreen.Mode = mode;
        NotifyPlayer(notice);
    }

    private VoyageBoatEquipmentState CaptureBoatEquipment()
    {
        bool simulatesBilge = _boat.UsesSpeedModifier(BoatSpeedModifiers.BilgeWater);
        return new(_boat.Engine.Mode == BoatEngineMode.Running,
            (VoyageSaveWiperMode)_windscreen.Mode, _windscreen.Defrost, _boat.Panel.Powered,
            _boat.DeckDevices.Aim.X, _boat.DeckDevices.Aim.Y, simulatesBilge ? _bilge.Liters : _savedBilgeLiters,
            _boat.Engine.FuelLiters, _boat.Engine.OilTemperatureC, BearingTarget.Id,
            simulatesBilge ? _bilge.AutomaticPumpActive : _savedBilgeAutoPumpActive);
    }

    private void RestoreBoatEquipment(VoyageBoatEquipmentState state)
    {
        _boat.Engine.Restore(state.EngineRunning, state.FuelLiters, state.OilTemperatureC);
        _windscreen.Mode = (WiperMode)state.WiperMode;
        _windscreen.Defrost = state.DefrostEnabled;
        _boat.Panel.SetSearchlight(state.SearchlightEnabled);
        _boat.DeckDevices.RestoreAim(new(state.SearchlightYawRadians, state.SearchlightPitchRadians));
        if (_boat.UsesSpeedModifier(BoatSpeedModifiers.BilgeWater))
        {
            _bilge.Restore(state.BilgeLiters, state.BilgeAutoPumpActive);
            _boat.SetBilgeWater(state.BilgeLiters);
        }
        else
        {
            _savedBilgeLiters = state.BilgeLiters;
            _savedBilgeAutoPumpActive = state.BilgeAutoPumpActive;
        }
        UpdatePanelLamps();
    }

    private void ResetBoatSystemsHistory()
    {
        _windscreen.ResetHistory();
        _hornAudio.Reset();
        _electrical.Reset();
        _nextRimSample = 0f;
    }

    private void ReleaseBoatSystems()
    {
        _boat.DeckDevices.HornSounded -= OnHornSounded;
        _windscreen.WiperReversed -= OnWiperReversed;
        if (_boat.Panel.BilgeEnabled) _boat.Panel.ManualPump -= SetManualPump;
    }
}
