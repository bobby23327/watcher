using Godot;
using System;
using System.Buffers.Binary;
using Watcher.Domain.Acoustics;

internal partial class SavePunchClock : Node3D
{
    private const float FeedDepthMeters = .067f;
    private const float PressRadians = .43f;
    private const double FeedSeconds = .14d;
    private const double DwellSeconds = .09d;
    private const double ReturnSeconds = .24d;
    private const float GripRadiusMeters = .019f;
    private const float LeverGripPressure = .5f;
    private const int StampSampleRate = 24000;
    private const float StampSoundSeconds = .20f;
    private const float LatchClickDelaySeconds = .073f;
    private Node3D _lever, _card;
    private Marker3D _grip;
    private Label3D _ink;
    private AudioStreamPlayer3D _stampSound;
    private Tween _stamp;
    private ImmersionAudio _audio;
    private ShipsClock _dial;

    internal Marker3D Aim { get; private set; }
    internal bool Stamping => _stamp?.IsRunning() == true;

    public override void _Ready()
    {
        Aim = GetNode<Marker3D>("Aim");
        _lever = GetNode<Node3D>("Lever");
        _grip = _lever.GetNode<Marker3D>("Grip");
        _card = GetNode<Node3D>("InsertCard");
        _ink = _card.GetNode<Label3D>("StampInk");
        _stampSound = GetNode<AudioStreamPlayer3D>("Strike");
        _stampSound.Stream = StampStream();
        _dial = GetNode<ShipsClock>("Movement");
    }

    internal void BindAudio(ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _audio = audio;
        _stampSound.Bus = audio.LocalBus;
    }

    internal void PresentStamp(int minuteOfDay)
    {
        if (Stamping) throw new InvalidOperationException("The punch clock is already stamping a card.");
        _ink.Text = new TimeOnly(minuteOfDay / IslandClock.MinutesPerHour, minuteOfDay % IslandClock.MinutesPerHour)
            .ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        _card.Show();
        _ink.Hide();
        float top = _card.Position.Y;
        float resting = _lever.Rotation.X;
        _stamp = CreateTween().SetTrans(Tween.TransitionType.Sine);
        _stamp.TweenProperty(_card, "position:y", top - FeedDepthMeters, FeedSeconds);
        _stamp.Parallel().TweenProperty(_lever, "rotation:x", resting + PressRadians, FeedSeconds);
        _stamp.TweenCallback(Callable.From(Strike));
        _stamp.TweenInterval(DwellSeconds);
        _stamp.TweenProperty(_card, "position:y", top, ReturnSeconds);
        _stamp.Parallel().TweenProperty(_lever, "rotation:x", resting, ReturnSeconds);
        _stamp.TweenCallback(Callable.From(_card.Hide));
    }

    internal KeeperHandContact Contact(KeeperHand hand)
    {
        var grip = _grip.GetGlobalTransformInterpolated();
        var basis = KeeperArmSolver.SurfaceBasis(hand, grip.Basis.Y, -grip.Basis.Z);
        return new(new(basis, grip.Origin), KeeperGrip.Cylinder, GripRadiusMeters, LeverGripPressure);
    }

    internal void ShowTime(int minuteOfDay) => _dial.ShowTime(minuteOfDay);

    private void Strike()
    {
        _ink.Show();
        _audio.Voices.Play(_stampSound, AcousticVoiceClass.Focus);
    }

    private static AudioStreamWav StampStream()
    {
        int frames = Mathf.RoundToInt(StampSampleRate * StampSoundSeconds);
        var data = new byte[frames * sizeof(short)];
        for (int i = 0; i < frames; i++)
        {
            float time = (float)i / StampSampleRate;
            float wave = StampImpact(time) + .35f * StampImpact(time - LatchClickDelaySeconds);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * sizeof(short)), (short)(wave * short.MaxValue));
        }
        return new AudioStreamWav { Data = data, MixRate = StampSampleRate, Format = AudioStreamWav.FormatEnum.Format16Bits };
    }

    private static float StampImpact(float time)
    {
        if (time < 0f) return 0f;
        float attack = Mathf.SmoothStep(0f, .002f, time);
        float frame = .43f * Mathf.Sin(Mathf.Tau * 153f * time) * Mathf.Exp(-48f * time);
        float striker = .34f * Mathf.Sin(Mathf.Tau * 1237f * time) * Mathf.Exp(-115f * time);
        return attack * (frame + striker);
    }
}
