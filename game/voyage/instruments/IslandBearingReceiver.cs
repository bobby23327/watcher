using Godot;
using System;

public partial class IslandBearingReceiver : Node3D
{
    private const float ReadoutWidthMeters = 0.124f;
    private const float WeakSignalThreshold = 0.22f;
    private const float WeakRecoveryThreshold = 0.15f;
    private const float LostSignalThreshold = 0.77f;
    private const float LostRecoveryThreshold = 0.63f;
    private const float MaxBearingErrorRadians = 0.48f;
    private enum Signal { Tracking, Weak, Lost }

    private Node3D _pointer;
    private Label3D _callsign;
    private Label3D _degrees;
    private Label3D _signalStatus;
    private float _nominalCallsignPixelSize;
    private int? _displayedDegrees;
    private HandControl _tuner;
    private bool _alternateStop;
    private Signal _signal;

    public override void _Ready() => BindIndicators();

    internal void ShowBearing(string islandCallsign, float relativeBearingRadians) =>
        ShowBearing(islandCallsign, relativeBearingRadians, 0f, 0f);

    internal void ShowBearing(string islandCallsign, float relativeBearingRadians, float interference, float seconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(islandCallsign);
        if (!float.IsFinite(relativeBearingRadians)) throw new ArgumentOutOfRangeException(nameof(relativeBearingRadians));
        if (!float.IsFinite(interference) || interference is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(interference));
        if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        BindIndicators();
        if (_callsign.Text != islandCallsign) TuneCallsign(islandCallsign);
        UpdateSignal(interference);
        if (_signal == Signal.Lost) return;

        float bearing = relativeBearingRadians;
        if (_signal == Signal.Weak)
        {
            float sway = (float)(0.7 * Math.Sin(seconds * 5.8) + 0.3 * Math.Sin(seconds * 13.1));
            bearing += interference * MaxBearingErrorRadians * sway;
        }
        bearing = Mathf.Wrap(bearing, -Mathf.Pi, Mathf.Pi);
        _pointer.Rotation = Vector3.Forward * bearing;
        _pointer.Visible = true;
        int degrees = Mathf.RoundToInt(Mathf.RadToDeg(bearing));
        if (degrees == _displayedDegrees) return;
        _degrees.Text = FormatRelativeDegrees(degrees);
        _displayedDegrees = degrees;
    }

    private void UpdateSignal(float interference)
    {
        Signal next = interference switch
        {
            >= LostSignalThreshold => Signal.Lost,
            >= LostRecoveryThreshold when _signal == Signal.Lost => Signal.Lost,
            >= WeakSignalThreshold => Signal.Weak,
            >= WeakRecoveryThreshold when _signal == Signal.Weak => Signal.Weak,
            _ => Signal.Tracking,
        };
        if (next == _signal) return;
        _signal = next;
        _signalStatus.Visible = next == Signal.Weak;
        _displayedDegrees = null;
        if (next != Signal.Lost) return;
        _pointer.Visible = false;
        _degrees.Text = "NO LOCK";
    }

    private void BindIndicators()
    {
        if (_pointer != null) return;
        _pointer = GetNode<Node3D>("Housing/BearingPointer");
        _callsign = GetNode<Label3D>("Callsign");
        _degrees = GetNode<Label3D>("RelativeDegrees");
        _signalStatus = GetNode<Label3D>("SignalStatus");
        _tuner = GetNode<HandControl>("Tuner");
        _tuner.Grip = KeeperGrip.Pinch;
        _nominalCallsignPixelSize = _callsign.PixelSize;
        _pointer.Visible = false;
    }

    private void TuneCallsign(string callsign)
    {
        _alternateStop = !_alternateStop;
        _tuner.SetDemand(_alternateStop ? 1 : 0);
        float width = _callsign.Font.GetStringSize(callsign, fontSize: _callsign.FontSize).X;
        if (width <= 0f) throw new ArgumentException("The receiver needs a visible island callsign.", nameof(callsign));
        _callsign.PixelSize = Mathf.Min(_nominalCallsignPixelSize, ReadoutWidthMeters / width);
        _callsign.Text = callsign;
    }

    internal KeeperHandContact TunerContact(KeeperHand hand) => _tuner.Contact(hand, .65f);

    private static string FormatRelativeDegrees(int degrees) => degrees switch
    {
        0 => "000°",
        -180 or 180 => "180°",
        > 0 => $"STBD {degrees:000}°",
        _ => $"PORT {-degrees:000}°",
    };
}
