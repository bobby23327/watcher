using Godot;

internal sealed partial class VoyageRuntime
{
    private const float ListenSpeed = 0.7f;
    private const float NeutralOil = 0.06f;
    private const float HoistSeconds = 0.74f;
    private static readonly Vector3 CanisterRest = new(-0.82f, 0.64f, 1.47f);
    private OffshoreSound _offshoreSound;
    private Vector3 _hoistFrom;
    private float _hoistElapsed;
    private bool _whaleBlew;
    private bool _heardWhale;
    private SealEncounterPhase? _heardSeal;
    private float _windowFog;
    private MeshInstance3D _windshield;
    private StandardMaterial3D _condensation;
    private Color _dryGlass;

    private void PrepareOffshorePresentation()
    {
        _offshoreSound = new(this, _station.Audio);
        _boat.OffshoreHullImpact += OnOffshoreHullImpact;
        _recoveredCanister = new MeshInstance3D { Name = "HoistedCanister", Visible = false };
        _boat.AddChild(_recoveredCanister);
        _iceSample = new MeshInstance3D { Name = "IceSampleOnDeck", Visible = false, Position = new(0.89f, 0.57f, 1.52f) };
        _boat.AddChild(_iceSample);
        _windshield = _boat.GetNode<MeshInstance3D>("Deck/Windshield");
    }

    private void ReleaseOffshorePresentation()
    {
        if (_offshoreSound == null) return;
        _boat.OffshoreHullImpact -= OnOffshoreHullImpact;
        _offshoreSound.Reset();
        if (_station.Audio.IsInsideTree()) _station.Audio.SetOffshoreFog(0f);
    }

    private void ResetOffshorePresentation()
    {
        _pendingCanister = 0;
        _offshoreHookId = 0;
        _whaleBlew = _heardWhale = false;
        _heardSeal = null;
        _windowFog = 0f;
        _recoveredCanister.Hide();
        _iceSample.Hide();
        SetHydrophone(false);
        _boat.Panel.SetRecoveredChartVisible(_canisterProgress != OffshoreCanisterProgress.Unfound);
        _offshoreSound.Reset();
    }

    private void StepOffshorePresentation(float delta, bool near)
    {
        float fog = near ? _phenomena.FogAt(_player.Lens.GlobalPosition) : 0f;
        _windowFog = Mathf.MoveToward(_windowFog, _player.Piloting ? fog : 0f, delta * 0.8f);
        _station.Audio.SetOffshoreFog(fog);
        if (_phenomena.Whale is { } whale && near)
        {
            if (!_whaleBlew)
            {
                PlayOffshoreCue(OffshoreCue.Blow, whale.Position);
                _whaleBlew = true;
            }
            if (_hydrophoneDeployed && !_heardWhale)
            {
                PlayOffshoreCue(OffshoreCue.Whale, whale.Position);
                _heardWhale = true;
            }
        }
        else _whaleBlew = _heardWhale = false;
        if (_phenomena.Seals is { } seals && near)
        {
            if (_heardSeal != seals.Phase) PlayOffshoreCue(OffshoreCue.Seal, seals.Position);
            _heardSeal = seals.Phase;
        }
        else _heardSeal = null;
    }

    private void PresentOffshore(float delta)
    {
        if (_offshoreSound == null) return;
        if (_boatVisuals) PresentCondensation();
        PresentCanister(delta);
    }

    private void PresentCondensation()
    {
        if (_windowFog == 0f)
        {
            if (_condensation != null && _windshield.MaterialOverride == _condensation) _windshield.MaterialOverride = null;
            return;
        }
        if (_condensation == null)
        {
            var baseGlass = (StandardMaterial3D)_windshield.GetActiveMaterial(0);
            _condensation = (StandardMaterial3D)baseGlass.Duplicate();
            _dryGlass = _condensation.AlbedoColor;
        }
        if (_windshield.MaterialOverride == null) _windshield.MaterialOverride = _condensation;
        Color color = _dryGlass.Lerp(new Color(0.68f, 0.76f, 0.78f, 0.29f), _windowFog * 0.72f);
        if (_condensation.AlbedoColor != color) _condensation.AlbedoColor = color;
    }

    private void ToggleOffshoreHydrophone()
    {
        if (_phenomena == null) return;
        if (_hydrophoneDeployed)
        {
            SetHydrophone(false);
            NotifyPlayer("水听器已收起");
        }
        else if (CanListen(_player.HelmDrive().Y))
        {
            SetHydrophone(true);
            NotifyPlayer("水听器已下放  ·  推进回空挡");
        }
        else NotifyPlayer("请先收油并等船速放缓，再下放水听器");
    }

    private bool CanListen(float throttle)
    {
        if (!_player.Piloting || !AllowsHandInput || Mathf.Abs(throttle) > NeutralOil) return false;
        Vector2 relative = _boat.VelocityXZ - Sea.SampleVoyageDrift(Xz(_boat.GlobalPosition)).Velocity;
        return relative.LengthSquared() <= ListenSpeed * ListenSpeed;
    }

    private void StepHydrophone(float throttle)
    {
        if (_hydrophoneDeployed && (!AllowsHandInput || !_player.Piloting || Mathf.Abs(throttle) > NeutralOil))
            SetHydrophone(false);
    }

    private void SetHydrophone(bool deployed)
    {
        _hydrophoneDeployed = deployed;
        _boat.SetOffshoreEngineQuiet(deployed);
        _boat.Panel.SetHydrophoneDeployed(deployed);
        if (deployed) _heardWhale = false;
        else _offshoreSound.Stop(OffshoreCue.Whale);
    }

    private void HoistCanister(Vector3 from)
    {
        _recoveredCanister.Mesh ??= FlotsamVisuals.MakeCanisterMesh();
        _hoistFrom = from;
        _hoistElapsed = 0f;
        _recoveredCanister.GlobalPosition = from;
        _recoveredCanister.Show();
        _recoveredCanister.ResetPhysicsInterpolation();
        PlayOffshoreCue(OffshoreCue.Canister, from);
    }

    private void PresentCanister(float delta)
    {
        if (_pendingCanister == 0 || _hoistElapsed >= HoistSeconds) return;
        _hoistElapsed = Mathf.Min(HoistSeconds, _hoistElapsed + delta);
        float t = _hoistElapsed / HoistSeconds;
        Vector3 tray = _boat.GetGlobalTransformInterpolated() * CanisterRest;
        _recoveredCanister.GlobalPosition = _hoistFrom.Lerp(tray, Mathf.SmoothStep(0f, 1f, t)) +
            Vector3.Up * (0.7f * Mathf.Sin(Mathf.Pi * t));
        if (t >= 1f) _recoveredCanister.Position = CanisterRest;
    }

    private void ShowIceSample()
    {
        _iceSample.Mesh ??= new SphereMesh
        {
            Radius = 0.21f, Height = 0.17f, RadialSegments = 5, Rings = 2,
            Material = new StandardMaterial3D { AlbedoColor = new(0.58f, 0.78f, 0.82f), Roughness = 0.37f },
        };
        _iceSample.Show();
    }

    private void OnOffshoreHullImpact(BoatHullImpact impact) => PlayOffshoreCue(OffshoreCue.Container, impact.Position);

    private void PlayOffshoreCue(OffshoreCue cue, Vector3 at) => _offshoreSound?.Play(cue, at);

    private void RebaseOffshoreSound(Vector3 shift)
    {
        _hoistFrom += shift;
        _offshoreSound?.Rebase(shift);
    }
}
