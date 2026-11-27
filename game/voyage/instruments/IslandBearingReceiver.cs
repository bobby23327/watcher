using Godot;
using System;

public partial class IslandBearingReceiver : Node3D
{
    private const float ReadoutWidthMeters = 0.124f;
    private Node3D _pointer;
    private Label3D _callsign;
    private Label3D _degrees;
    private float _nominalCallsignPixelSize;
    private int? _displayedDegrees;
    private HandControl _tuner;
    private bool _alternateStop;

    public override void _Ready() => BindIndicators();

    internal void ShowBearing(string islandCallsign, float relativeBearingRadians)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(islandCallsign);
        if (!float.IsFinite(relativeBearingRadians)) throw new ArgumentOutOfRangeException(nameof(relativeBearingRadians));
        BindIndicators();
        if (_callsign.Text != islandCallsign) TuneCallsign(islandCallsign);
        float bearing = Mathf.Wrap(relativeBearingRadians, -Mathf.Pi, Mathf.Pi);
        _pointer.Rotation = Vector3.Forward * bearing;
        _pointer.Visible = true;
        int degrees = Mathf.RoundToInt(Mathf.RadToDeg(bearing));
        if (degrees == _displayedDegrees) return;
        _degrees.Text = FormatRelativeDegrees(degrees);
        _displayedDegrees = degrees;
    }

    private void BindIndicators()
    {
        if (_pointer != null) return;
        _pointer = GetNode<Node3D>("Housing/BearingPointer");
        _callsign = GetNode<Label3D>("Callsign");
        _degrees = GetNode<Label3D>("RelativeDegrees");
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
