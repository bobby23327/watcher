using Godot;
using System;

internal enum HelmButton { Searchlight, Sounding, Bearing, Engine, Wiper, Defrost, Bilge, Hydrophone }

public partial class HelmPanel : Node3D
{
    private const float HalfKeyPitch = .0325f;
    private const float HalfKeyWidth = .030f;
    private const float CapTravel = .008f;
    private const float CapFace = .035f;
    private const int HydrophoneIconFrame = 3;

    private static readonly Color LegendGlow = new(.49f,.78f,.67f);
    private static readonly Color FocusGlow = new(.91f,1f,.84f);
    private readonly Key[] _keys = new Key[Enum.GetValues<HelmButton>().Length];
    private readonly record struct Key(Vector2 Center, MeshInstance3D Cap, MeshInstance3D Lamp, Sprite3D Icon, Label3D Legend);
    private MeshInstance3D _housingExtension;
    private bool _offshoreInstrumentsVisible = true;
    private bool _recoveredChartVisible;
    [Export] public SpotLight3D Searchlight { get; set; }
    [Export] public HydrophoneReel Hydrophone { get; set; }
    [Export] public Node3D RecoveredNavigation { get; set; }
    [Export] public SpotLight3D ChartLight { get; set; }
    internal BoatDeckDevices DeckDevices { get; set; }
    internal event Action<HelmButton> Command;
    internal event Action<bool> ManualPump;
    internal bool BilgeEnabled { get; set; } = true;
    internal bool Powered => Searchlight.Visible;
    internal bool HydrophoneDeployed => Hydrophone.Deployed;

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
            var icon = cap.GetNodeOrNull<Sprite3D>("Icon");
            var legend = icon == null ? cap.GetNode<Label3D>("Legend") : null;
            if (icon != null) icon.Frame = key == HelmButton.Hydrophone ? HydrophoneIconFrame : (int)key;
            else legend.Text = key switch
            {
                HelmButton.Engine => "ENGINE",
                HelmButton.Wiper => "WIPER",
                HelmButton.Defrost => "DEFOG",
                HelmButton.Bilge => "PUMP",
                _ => throw new InvalidOperationException($"An icon is required for the {key} key."),
            };
            _keys[(int)key] = new(new(root.Position.X, root.Position.Y), cap, cap.GetNode<MeshInstance3D>("Power"), icon, legend);
        }
        Highlight(null);
        SetSearchlight(Powered);
    }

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
            if ((HelmButton)i == HelmButton.Bilge && !BilgeEnabled) continue;
            var offset = new Vector2(point.X, point.Y) - _keys[i].Center;
            if (Mathf.Abs(offset.X) <= HalfKeyWidth && Mathf.Abs(offset.Y) <= HalfKeyPitch)
                return (HelmButton)i;
        }
        return null;
    }

    internal void Highlight(HelmButton? key)
    {
        for (int i = 0; i < _keys.Length; i++)
        {
            var color = (HelmButton)i == key ? FocusGlow : LegendGlow;
            if (_keys[i].Icon is { } icon) icon.Modulate = color;
            else _keys[i].Legend.Modulate = color;
        }
    }

    internal void Depress(HelmButton key, float travel)
    {
        _keys[(int)key].Cap.Position = new(0f, 0f, .025f - CapTravel * travel);
        if (key is HelmButton.Sounding or HelmButton.Bearing) SetLamp(key, travel > .5f);
    }

    internal float PadHeight(float pressure) => CapFace - CapTravel * pressure;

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

    internal void SetLamp(HelmButton key, bool lit)
    {
        var lamp = _keys[(int)key].Lamp;
        if (lamp.Visible != lit) lamp.Visible = lit;
    }
}
