using Godot;

public partial class PatrolPlayer
{
    private const float HookFocusMarginMeters = .33f, HookDefocusMeters = 1.65f;
    private const float TelescopeBodyCenterMeters = .06f, TelescopeFocusMarginMeters = .18f;
    private const float TelescopeDefocusMeters = 2.4f, TelescopeFocusStart = .05f, TelescopeFocusFull = .30f;
    private const float CompassFocusMarginMeters = .14f, CompassDefocusMeters = 1.8f;
    private const float InspectionBlur = .026f;
    private const float TelescopeFocusReturnSeconds = .12f;
    private const float ExposureMeterSeconds = 1f / 30f;
    private const float BrightAdaptationSeconds = .18f, DarkAdaptationSeconds = 1.05f;
    private const float ExposureStopTolerance = .002f;
    private const float NightFillEnergy = .28f, DayFillEnergy = .69f;
    private const float NightShelterStops = .28f, DayShelterStops = .58f, FresnelStops = -.62f;
    private const float BeaconIgnitionGlareStops = -.26f, BeaconIgnitionGlareDecaySeconds = .85f;
    private const float BeaconIgnitionMaxDistanceMeters = 180f, BeaconIgnitionFacingCosine = .22f;
    private const float FresnelFullRangeMeters = 2.3f, FresnelFadeRangeMeters = 4.25f;
    private const float FresnelFullHeightMeters = .9f, FresnelFadeHeightMeters = 1.7f;
    private const float FresnelGazeOuterCosine = .90f, FresnelGazeInnerCosine = .99f;
    private const float FresnelWickFraction = .58f;

    private enum LensInspection { None, ChestRack }
    private readonly record struct LensFocus(float Distance, float Transition, float Amount);

    private WatchStation _lensStation;
    private CameraAttributes _inheritedLensOverride;
    private CameraAttributesPractical _authoredLensAttributes, _localLensAttributes;
    private LensInspection _lensInspection;
    private LensFocus _telescopeBodyFocus;
    private float _telescopeBodyWeight, _telescopeFieldWeight;
    private float _exposureSampleIn, _targetExposureStops, _exposureStops, _ignitionGlareStops;
    private bool _lensSupportsDof, _lensReducedFlashes;
    internal bool ReducedFlashes => _lensReducedFlashes;
    internal float StationDaylight => _lensStation?.Clock is { } clock
        ? Mathf.SmoothStep(-0.06f, 0.24f, clock.Daylight.SunDirection.Y) : 0f;

    private void BindLensPresentation(WatchStation station)
    {
        _lensStation = station;
        _lensSupportsDof = RenderingServer.GetCurrentRenderingMethod() is "forward_plus" or "mobile";
        if ((Lens.Attributes ?? Lens.GetWorld3D().CameraAttributes) is CameraAttributesPractical authored)
            CopyLensAttributes(authored);
    }

    private void ReleaseLensPresentation()
    {
        ResetLensPresentation();
        _lensStation = null;
        _authoredLensAttributes = _localLensAttributes = null;
        _inheritedLensOverride = null;
    }

    private void ResetLensPresentation()
    {
        ResetLensFocus();
        _exposureSampleIn = _targetExposureStops = _exposureStops = _ignitionGlareStops = 0f;
        RestoreLensAttributes();
    }

    private void ResetLensFocus()
    {
        _lensInspection = LensInspection.None;
        _telescopeBodyWeight = _telescopeFieldWeight = 0f;
    }

    private void RefreshLensComfort()
    {
        if (Comfort.ReducedMotion) ResetLensPresentation();
    }

    internal void SetLensReducedFlashes(bool reduced)
    {
        if (_lensReducedFlashes == reduced) return;
        _lensReducedFlashes = reduced;
        _exposureSampleIn = 0f;
        _ignitionGlareStops = 0f;
        if (!reduced || _exposureStops >= 0f) return;
        _exposureStops = 0f;
        _localLensAttributes.ExposureMultiplier = _authoredLensAttributes.ExposureMultiplier;
    }

    private void AdvanceLensPresentation(float delta)
    {
        if (_lensStation == null || !HasControlInput || !Lens.Current || Comfort.ReducedMotion) return;
        var current = Lens.Attributes;
        var previous = current == _localLensAttributes ? _inheritedLensOverride : current;
        if ((previous ?? Lens.GetWorld3D().CameraAttributes) is not CameraAttributesPractical authored)
        {
            ResetLensPresentation();
            return;
        }
        AdvanceEyeAdaptation(delta, authored.AutoExposureEnabled);
        bool changesFocus = _lensSupportsDof && (InspectingHooks || _viewingScope != null ||
            _viewingCompass != null || _lensInspection != LensInspection.None ||
            _telescopeBodyWeight > 0f || _telescopeFieldWeight > 0f);
        if (!changesFocus && _exposureStops == 0f)
        {
            if (current != null && current == _localLensAttributes) Lens.Attributes = previous;
            return;
        }
        PresentLensAttributes(delta, authored, previous, changesFocus);
    }

    private void PresentLensAttributes(float delta, CameraAttributesPractical authored,
        CameraAttributes previous, bool changesFocus)
    {
        bool farEnabled = authored.DofBlurFarEnabled;
        var distant = new LensFocus(authored.DofBlurFarDistance, authored.DofBlurFarTransition, authored.DofBlurAmount);
        var focus = changesFocus ? UpdateLensFocus(delta, distant, farEnabled) : distant;
        if (focus == distant && _exposureStops == 0f)
        {
            RestoreLensAttributes();
            return;
        }
        if (_authoredLensAttributes != authored) CopyLensAttributes(authored);
        ApplyLensAttributes(farEnabled, focus, authored.ExposureMultiplier);
        if (Lens.Attributes == _localLensAttributes) return;
        _inheritedLensOverride = previous;
        Lens.Attributes = _localLensAttributes;
    }

    private void CopyLensAttributes(CameraAttributesPractical authored)
    {
        _authoredLensAttributes = authored;
        _localLensAttributes = (CameraAttributesPractical)authored.Duplicate();
    }

    private void RestoreLensAttributes()
    {
        if (_localLensAttributes != null && IsInstanceValid(Lens) && Lens.Attributes == _localLensAttributes)
            Lens.Attributes = _inheritedLensOverride;
    }

    private void ApplyLensAttributes(bool farEnabled, LensFocus focus, float baseExposure)
    {
        var local = _localLensAttributes;
        if (local.DofBlurFarEnabled != farEnabled) local.DofBlurFarEnabled = farEnabled;
        if (local.DofBlurFarDistance != focus.Distance) local.DofBlurFarDistance = focus.Distance;
        if (local.DofBlurFarTransition != focus.Transition) local.DofBlurFarTransition = focus.Transition;
        if (local.DofBlurAmount != focus.Amount) local.DofBlurAmount = focus.Amount;
        float exposure = baseExposure * Mathf.Pow(2f, _exposureStops);
        if (local.ExposureMultiplier != exposure) local.ExposureMultiplier = exposure;
    }

    private LensFocus UpdateLensFocus(float delta, LensFocus distant, bool farEnabled)
    {
        if (!farEnabled || distant.Distance <= 0f || distant.Transition <= 0f || distant.Amount <= 0f)
        {
            ResetLensFocus();
            return distant;
        }
        var eye = Lens.GetCameraTransform();
        var focus = InspectionFocus(eye, distant);
        if (_viewingCompass is { } compass && compass.Raise > 0f)
        {
            var dial = compass.GetGlobalTransformInterpolated().Origin;
            var near = NearFocus(eye, dial, CompassFocusMarginMeters, CompassDefocusMeters, distant.Amount);
            focus = BlendFocus(focus, near, compass.Raise);
        }
        AdvanceTelescopeFocus(delta, eye, distant.Amount);
        if (_telescopeFieldWeight == 0f && _telescopeBodyWeight == 0f) return focus;
        float worldWeight = 1f - _telescopeFieldWeight;
        // The clear field covers both a nearby buoy and the farthest visible islands.
        var field = distant with { Distance = Lens.Far + distant.Transition };
        if (worldWeight == 0f) return field;
        var body = BlendFocus(focus, _telescopeBodyFocus, _telescopeBodyWeight / worldWeight);
        return BlendFocus(body, field, _telescopeFieldWeight);
    }

    private LensFocus InspectionFocus(Transform3D eye, LensFocus distant)
    {
        if (InspectingHooks) _lensInspection = LensInspection.ChestRack;
        if (_lensInspection == LensInspection.ChestRack && HookViewBlend is > 0f and var chestWeight)
        {
            var near = NearFocus(eye, HookRackCenter, HookFocusMarginMeters, HookDefocusMeters, distant.Amount);
            return BlendFocus(distant, near, chestWeight);
        }
        _lensInspection = LensInspection.None;
        return distant;
    }

    private void AdvanceTelescopeFocus(float delta, Transform3D eye, float baseBlur)
    {
        if (_viewingScope is not { } scope)
        {
            float step = delta / TelescopeFocusReturnSeconds;
            _telescopeFieldWeight = Mathf.MoveToward(_telescopeFieldWeight, 0f, step);
            _telescopeBodyWeight = Mathf.MoveToward(_telescopeBodyWeight, 0f, step);
            return;
        }
        _telescopeFieldWeight = scope.EyeCup;
        _telescopeBodyWeight = (1f - _telescopeFieldWeight) * Mathf.SmoothStep(TelescopeFocusStart, TelescopeFocusFull, scope.Raise);
        if (_telescopeBodyWeight == 0f) return;
        var tube = scope.GetGlobalTransformInterpolated() * (Vector3.Down * TelescopeBodyCenterMeters);
        _telescopeBodyFocus = NearFocus(eye, tube, TelescopeFocusMarginMeters, TelescopeDefocusMeters, baseBlur);
    }

    private LensFocus NearFocus(Transform3D eye, Vector3 target, float margin, float transition, float baseBlur)
    {
        float depth = (eye.Origin - target).Dot(eye.Basis.Z);
        return new(Mathf.Max(Lens.Near, depth) + margin, transition, Mathf.Max(baseBlur, InspectionBlur));
    }

    private static LensFocus BlendFocus(LensFocus from, LensFocus to, float weight) => weight <= 0f ? from : new(
        FocusDistance(from.Distance, to.Distance, weight),
        FocusDistance(from.Transition, to.Transition, weight),
        Mathf.Lerp(from.Amount, to.Amount, weight));

    private static float FocusDistance(float from, float to, float weight) =>
        1f / Mathf.Lerp(1f / from, 1f / to, weight);

    internal void TriggerBeaconIgnitionGlare()
    {
        if (_lensStation == null || _lensReducedFlashes || Comfort.ReducedMotion || HandExposure.Sheltered) return;
        Vector3? beaconWorld = _lensStation.Beacon is { } beacon && IsInstanceValid(beacon)
            ? beacon.GlobalPosition
            : _lensStation.ResidentBeacon is { } resident && IsInstanceValid(resident)
                ? resident.GlobalPosition
                : null;
        if (beaconWorld is not { } target) return;
        var eye = Lens.GetCameraTransform();
        var toBeacon = target - eye.Origin;
        float distance = toBeacon.Length();
        if (distance <= 0.1f || distance > BeaconIgnitionMaxDistanceMeters) return;
        float facing = (-eye.Basis.Z).Dot(toBeacon / distance);
        if (facing < BeaconIgnitionFacingCosine) return;
        float weight = Mathf.SmoothStep(BeaconIgnitionFacingCosine, 0.78f, facing) *
            (1f - Mathf.SmoothStep(45f, BeaconIgnitionMaxDistanceMeters, distance));
        _ignitionGlareStops = Mathf.Min(_ignitionGlareStops, BeaconIgnitionGlareStops * Mathf.Max(0.45f, weight));
        _exposureSampleIn = 0f;
    }

    private void AdvanceEyeAdaptation(float delta, bool nativeAutoExposure)
    {
        if (nativeAutoExposure)
        {
            _exposureStops = _ignitionGlareStops = 0f;
            return;
        }
        if (_ignitionGlareStops < 0f)
        {
            _ignitionGlareStops *= Mathf.Exp(-delta / BeaconIgnitionGlareDecaySeconds);
            if (_ignitionGlareStops > -ExposureStopTolerance) _ignitionGlareStops = 0f;
        }
        _exposureSampleIn -= delta;
        if (_exposureSampleIn <= 0f)
        {
            _targetExposureStops = MeterExposure();
            _exposureSampleIn = ExposureMeterSeconds;
        }
        float target = _targetExposureStops + _ignitionGlareStops;
        if (_exposureStops == target) return;
        float response = target < _exposureStops ? BrightAdaptationSeconds : DarkAdaptationSeconds;
        _exposureStops = Mathf.Lerp(_exposureStops, target, 1f - Mathf.Exp(-delta / response));
        if (Mathf.Abs(_exposureStops - target) <= ExposureStopTolerance)
            _exposureStops = target;
    }

    private float MeterExposure()
    {
        float shelterStops = 0f;
        if (HandExposure.Sheltered)
        {
            float fill = _lensStation.Ocean.Atmosphere.Environment.AmbientLightEnergy;
            shelterStops = Mathf.Lerp(NightShelterStops, DayShelterStops, Mathf.SmoothStep(NightFillEnergy, DayFillEnergy, fill));
        }
        if (_lensReducedFlashes || _lensStation.Beacon is not { Powered: true } beacon || !beacon.IsVisibleInTree())
            return shelterStops;
        return Mathf.Lerp(shelterStops, FresnelStops, FresnelMeter(Lens.GetCameraTransform(), beacon.GetGlobalTransformInterpolated()));
    }

    private static float FresnelMeter(Transform3D eye, Transform3D rotor)
    {
        var toRotor = rotor.Origin - eye.Origin;
        float distance = toRotor.Length();
        if (distance <= 0f || distance >= FresnelFadeRangeMeters) return 0f;
        var direction = toRotor / distance;
        float reach = 1f - Mathf.SmoothStep(FresnelFullRangeMeters, FresnelFadeRangeMeters, distance);
        float chamber = 1f - Mathf.SmoothStep(FresnelFullHeightMeters, FresnelFadeHeightMeters, Mathf.Abs(toRotor.Y));
        float gaze = Mathf.SmoothStep(FresnelGazeOuterCosine, FresnelGazeInnerCosine, -eye.Basis.Z.Dot(direction));
        float aperture = Mathf.SmoothStep(FresnelGazeOuterCosine, FresnelGazeInnerCosine, rotor.Basis.Z.Dot(direction));
        return chamber * reach * gaze * Mathf.Lerp(FresnelWickFraction, 1f, aperture);
    }
}
