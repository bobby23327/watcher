using Godot;
using System;

internal enum HelmButton { Searchlight, Sounding, Bearing, Hydrophone }

public partial class HelmPanel : Node3D
{
    private const float HalfKeyPitch = .0325f;
    private const float CapTravel = .008f;
    private const float CapFace = .035f;
    private const string ReleaseHint = "  ·  松开空格 返回驾驶";
    private static readonly Color LegendGlow = new(.49f,.78f,.67f);
    private static readonly Color FocusGlow = new(.91f,1f,.84f);
    private static readonly HelmButton[] Keys = Enum.GetValues<HelmButton>();
    private readonly MeshInstance3D[] _caps = new MeshInstance3D[Keys.Length];
    private readonly MeshInstance3D[] _indicators = new MeshInstance3D[Keys.Length];
    private readonly Sprite3D[] _icons = new Sprite3D[Keys.Length];
    private MeshInstance3D _housingExtension;
    private bool _offshoreInstrumentsVisible = true;
    private bool _recoveredChartVisible;
    [Export] public SpotLight3D Searchlight { get; set; }
    [Export] public HelmCompass Compass { get; set; }
    [Export] public HydrophoneReel Hydrophone { get; set; }
    [Export] public Node3D RecoveredNavigation { get; set; }
    [Export] public SpotLight3D ChartLight { get; set; }
    internal event Action<HelmButton> Command;
    internal bool Powered => Searchlight.Visible;
    internal bool HydrophoneDeployed => Hydrophone.Deployed;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Searchlight);
        ArgumentNullException.ThrowIfNull(Compass);
        ArgumentNullException.ThrowIfNull(Hydrophone);
        ArgumentNullException.ThrowIfNull(RecoveredNavigation);
        ArgumentNullException.ThrowIfNull(ChartLight);
        _housingExtension = GetNode<MeshInstance3D>("HousingExtension");
        foreach (var key in Keys)
        {
            _caps[(int)key] = GetNode<MeshInstance3D>($"{key}/Cap");
            _indicators[(int)key] = _caps[(int)key].GetNode<MeshInstance3D>("Power");
            var icon = _caps[(int)key].GetNode<Sprite3D>("Icon");
            icon.Frame = (int)key;
            icon.Modulate = LegendGlow;
            _icons[(int)key] = icon;
        }
        _indicators[(int)HelmButton.Searchlight].Visible = Powered;
    }

    internal float KeyHeight(HelmButton key) => _caps[(int)key].GetParent<Node3D>().Position.Y;

    internal HelmButton? KeyAt(Camera3D eye, float cursorY)
    {
        var pose = GetGlobalTransformInterpolated();
        for (int i = 0; i < _caps.Length; i++)
        {
            var key = (HelmButton)i;
            if (key == HelmButton.Hydrophone && !_offshoreInstrumentsVisible) continue;
            var center = new Vector3(0, KeyHeight(key), CapFace);
            if (!eye.IsPositionInFrustum(pose * center)) continue;
            float top = eye.UnprojectPosition(pose * (center + Vector3.Up * HalfKeyPitch)).Y;
            float bottom = eye.UnprojectPosition(pose * (center + Vector3.Down * HalfKeyPitch)).Y;
            if (cursorY >= Mathf.Min(top,bottom) && cursorY < Mathf.Max(top,bottom)) return key;
        }
        return null;
    }

    internal void Highlight(HelmButton? key)
    {
        for (int i = 0; i < _icons.Length; i++)
            _icons[i].Modulate = (HelmButton)i == key ? FocusGlow : LegendGlow;
    }

    internal void Depress(HelmButton key, float travel)
    {
        _caps[(int)key].Position = new(0,0,.025f - CapTravel * travel);
        if (key is HelmButton.Sounding or HelmButton.Bearing) _indicators[(int)key].Visible = travel > .5f;
    }

    internal float PadHeight(float pressure) => CapFace - CapTravel * pressure;

    internal string Instruction(HelmButton key, bool showButtonHints)
    {
        string action = key switch
        {
            HelmButton.Searchlight => Powered ? "关闭远光灯" : "打开远光灯",
            HelmButton.Sounding => "发出测深脉冲",
            HelmButton.Bearing => "切换测向目标岛",
            HelmButton.Hydrophone => HydrophoneDeployed ? "收回水听器" : "放下水听器",
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        return showButtonHints ? "左键 " + action + ReleaseHint : action;
    }

    internal void SetHydrophoneDeployed(bool deployed)
    {
        Hydrophone.SetDeployed(deployed);
        _indicators[(int)HelmButton.Hydrophone].Visible = deployed;
    }

    internal void SetRecoveredChartVisible(bool visible)
    {
        _recoveredChartVisible = visible;
        RecoveredNavigation.Visible = visible && _offshoreInstrumentsVisible;
    }

    internal void SetOffshoreInstrumentsVisible(bool enabled)
    {
        _offshoreInstrumentsVisible = enabled;
        Compass.Visible = enabled;
        Compass.SetPhysicsProcess(enabled);
        Hydrophone.Visible = enabled;
        _caps[(int)HelmButton.Hydrophone].GetParent<Node3D>().Visible = enabled;
        _housingExtension.Visible = enabled;
        ChartLight.Visible = enabled;
        SetRecoveredChartVisible(_recoveredChartVisible);
    }

    internal void Activate(HelmButton key)
    {
        if (key == HelmButton.Searchlight)
        {
            Searchlight.Visible = !Powered;
            _indicators[(int)key].Visible = Powered;
        }
        else (Command ?? throw new InvalidOperationException("This panel needs a voyage to operate its instruments."))(key);
    }
}
