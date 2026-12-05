using Godot;
using System;

internal enum HelmButton { Searchlight, Sounding, Bearing, Engine, Wiper, Defrost, Bilge, Hydrophone, LeaveHelm, Anchor }
internal enum HelmAnchorState { Raised, Lowering, Lowered, Raising }

public partial class HelmPanel : Node3D
{
    private const float HalfKeyPitch = .0315f;
    private const float HalfKeyWidth = .034f;
    private const float ExitHalfKeyWidth = .070f;
    private const float ExitHalfKeyHeight = .024f;
    private const float CapTravel = .008f;
    private const float CapFace = .035f;
    private const float MinimumBacklightGain = .55f;

    private static readonly Color LegendGlow = new(.64f, .84f, .74f);
    private static readonly Color FocusGlow = new(1f, .95f, .80f);
    private static readonly Color DisabledGlow = new(.30f, .36f, .33f);
    private static readonly Color ExitLegendGlow = new(.96f, .89f, .76f);
    private static readonly Color ExitFocusGlow = new(1f, .98f, .88f);

    private readonly Key[] _keys = new Key[Enum.GetValues<HelmButton>().Length];
    private readonly record struct Key(Vector2 Center, Vector2 HalfSize, MeshInstance3D Cap, MeshInstance3D Lamp, Sprite3D Icon);
    private MeshInstance3D _housingExtension;
    private HelmButton? _highlighted;
    private HelmAnchorState _anchorState;
    private float _backlight = 1f;
    private bool _bilgeEnabled = true;
    private bool _offshoreInstrumentsVisible = true;
    private bool _recoveredChartVisible;

    [Export] public SpotLight3D Searchlight { get; set; }
    [Export] public HydrophoneReel Hydrophone { get; set; }
    [Export] public Node3D RecoveredNavigation { get; set; }
    [Export] public SpotLight3D ChartLight { get; set; }
    internal BoatDeckDevices DeckDevices { get; set; }
    internal event Action<HelmButton> Command;
    internal event Action<bool> ManualPump;
    internal bool Powered => Searchlight.Visible;
    internal bool HydrophoneDeployed => Hydrophone.Deployed;
    internal HelmAnchorState AnchorState => _anchorState;

    internal bool BilgeEnabled
    {
        get => _bilgeEnabled;
        set
        {
            if (_bilgeEnabled == value) return;
            _bilgeEnabled = value;
            if (IsNodeReady()) RefreshHighlights();
        }
    }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Searchlight);
        ArgumentNullException.ThrowIfNull(Hydrophone);
        ArgumentNullException.ThrowIfNull(RecoveredNavigation);
        ArgumentNullException.ThrowIfNull(ChartLight);
        _housingExtension = GetNode<MeshInstance3D>("HousingExtension");
        foreach (var key in Enum.GetValues<HelmButton>())
        {
            var root = GetNode<Node3D>(key.ToString());
            var cap = root.GetNode<MeshInstance3D>("Cap");
            var icon = cap.GetNode<Sprite3D>("Icon");
            icon.Frame = (int)key;
            _keys[(int)key] = new(new(root.Position.X, root.Position.Y), HalfSizeFor(key),
                cap, cap.GetNode<MeshInstance3D>("Power"), icon);
        }
        Highlight(null);
        SetSearchlight(Powered);
        SetLamp(HelmButton.Anchor, _anchorState == HelmAnchorState.Lowered);
    }

    private static Vector2 HalfSizeFor(HelmButton key) => key == HelmButton.LeaveHelm
        ? new(ExitHalfKeyWidth, ExitHalfKeyHeight)
        : new(HalfKeyWidth, HalfKeyPitch);

    internal Vector2 KeyCenter(HelmButton key) => _keys[(int)key].Center;

    internal HelmButton? KeyAt(Camera3D eye, Vector2 cursor)
    {
        var inverse = GetGlobalTransformInterpolated().AffineInverse();
        var direction = inverse.Basis * eye.ProjectRayNormal(cursor);
        if (direction.Z >= -0.001f) return null;
        var origin = inverse * eye.ProjectRayOrigin(cursor);
        if (origin.Z < CapFace) return null;
        var point = origin + direction * ((CapFace - origin.Z) / direction.Z);
        for (int i = 0; i < _keys.Length; i++)
        {
            if ((HelmButton)i == HelmButton.Hydrophone && !_offshoreInstrumentsVisible) continue;
            if ((HelmButton)i == HelmButton.Bilge && !_bilgeEnabled) continue;
            var offset = new Vector2(point.X, point.Y) - _keys[i].Center;
            if (Mathf.Abs(offset.X) <= _keys[i].HalfSize.X && Mathf.Abs(offset.Y) <= _keys[i].HalfSize.Y)
                return (HelmButton)i;
        }
        return null;
    }

    internal void Highlight(HelmButton? key)
    {
        _highlighted = key;
        RefreshHighlights();
    }

    internal void SetBacklight(float voltage)
    {
        float gain = Mathf.Clamp(voltage, MinimumBacklightGain, 1f);
        if (Mathf.IsEqualApprox(_backlight, gain)) return;
        _backlight = gain;
        if (IsNodeReady()) RefreshHighlights();
    }

    private void RefreshHighlights()
    {
        for (int i = 0; i < _keys.Length; i++)
        {
            var button = (HelmButton)i;
            var color = IconColor(button, button == _highlighted);
            _keys[i].Icon.Modulate = new Color(color.R * _backlight, color.G * _backlight, color.B * _backlight, 1f);
        }
    }

    private Color IconColor(HelmButton key, bool focused) => key switch
    {
        HelmButton.LeaveHelm => focused ? ExitFocusGlow : ExitLegendGlow,
        HelmButton.Bilge when !_bilgeEnabled => DisabledGlow,
        _ => focused ? FocusGlow : LegendGlow,
    };

    internal void Depress(HelmButton key, float travel)
    {
        _keys[(int)key].Cap.Position = new(0f, 0f, .025f - CapTravel * travel);
        if (key is HelmButton.Sounding or HelmButton.Bearing or HelmButton.LeaveHelm) SetLamp(key, travel > .5f);
    }

    internal float PadHeight(float pressure) => CapFace - CapTravel * pressure;

    internal bool IsKeyBusy(HelmButton key) =>
        key == HelmButton.Anchor && _anchorState is HelmAnchorState.Lowering or HelmAnchorState.Raising;

    internal string Instruction(HelmButton key) => key switch
    {
        HelmButton.Searchlight => Powered ? ControlText.Local("关闭远光灯", "Turn searchlight off")
            : ControlText.Local("打开远光灯", "Turn searchlight on"),
        HelmButton.Sounding => ControlText.Local("发出测深脉冲", "Send depth pulse"),
        HelmButton.Bearing => ControlText.Local("切换测向目标岛", "Cycle bearing target"),
        HelmButton.Engine => _keys[(int)key].Lamp.Visible ? ControlText.Local("关闭发动机", "Stop engine")
            : ControlText.Local("启动发动机", "Start engine"),
        HelmButton.Wiper => ControlText.Local("切换雨刮模式", "Cycle wiper mode"),
        HelmButton.Defrost => _keys[(int)key].Lamp.Visible ? ControlText.Local("关闭除雾风机", "Turn defogger off")
            : ControlText.Local("开启除雾风机", "Turn defogger on"),
        HelmButton.Bilge => ControlText.Local("按住手动抽水", "Hold to pump bilge"),
        HelmButton.Hydrophone => HydrophoneDeployed ? ControlText.Local("收回水听器", "Recover hydrophone")
            : ControlText.Local("放下水听器", "Deploy hydrophone"),
        HelmButton.LeaveHelm => ControlText.Local("离开驾驶位", "Leave the helm"),
        HelmButton.Anchor => _anchorState switch
        {
            HelmAnchorState.Lowered => ControlText.Local("收起船锚", "Raise anchor"),
            HelmAnchorState.Raised => ControlText.Local("放下船锚", "Lower anchor"),
            HelmAnchorState.Raising => ControlText.Local("正在收锚…", "Raising anchor…"),
            HelmAnchorState.Lowering => ControlText.Local("正在放锚…", "Lowering anchor…"),
            _ => throw new ArgumentOutOfRangeException(nameof(_anchorState)),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    internal void Activate(HelmButton key)
    {
        if (key == HelmButton.Searchlight)
        {
            SetSearchlight(!Powered);
            Command?.Invoke(key);
            return;
        }
        (Command ?? throw new InvalidOperationException("This panel needs a voyage to operate its instruments."))(key);
    }

    internal void SetSearchlight(bool powered)
    {
        if (DeckDevices is { } devices) devices.SetPowered(powered);
        else Searchlight.Visible = powered;
        SetLamp(HelmButton.Searchlight, powered);
    }

    internal void SetPumpHeld(bool held) => ManualPump?.Invoke(held);

    internal void SetHydrophoneDeployed(bool deployed)
    {
        Hydrophone.SetDeployed(deployed);
        SetLamp(HelmButton.Hydrophone, deployed);
    }

    internal void SetRecoveredChartVisible(bool visible)
    {
        _recoveredChartVisible = visible;
        RecoveredNavigation.Visible = visible && _offshoreInstrumentsVisible;
    }

    internal void SetOffshoreInstrumentsVisible(bool enabled)
    {
        _offshoreInstrumentsVisible = enabled;
        Hydrophone.Visible = enabled;
        _keys[(int)HelmButton.Hydrophone].Cap.GetParent<Node3D>().Visible = enabled;
        _housingExtension.Visible = enabled;
        ChartLight.Visible = enabled;
        SetRecoveredChartVisible(_recoveredChartVisible);
    }

    internal void SetAnchorState(HelmAnchorState state)
    {
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        if (_anchorState == state) return;
        _anchorState = state;
        if (IsNodeReady()) SetLamp(HelmButton.Anchor, state == HelmAnchorState.Lowered);
    }

    internal void SetLamp(HelmButton key, bool lit)
    {
        var lamp = _keys[(int)key].Lamp;
        if (lamp.Visible != lit) lamp.Visible = lit;
    }
}
