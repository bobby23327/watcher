using Godot;
using System;

internal enum HelmButton { Searchlight, Sounding, Bearing }

public partial class HelmPanel : Node3D
{
    private const float HalfKeyPitch = .0325f;
    private const float CapTravel = .008f;
    private const float CapFace = .035f;
    private const string ReleaseHint = "  ·  松开空格 返回驾驶";
    private static readonly Color LegendGlow = new(.49f,.78f,.67f);
    private static readonly Color FocusGlow = new(.91f,1f,.84f);
    private readonly MeshInstance3D[] _caps = new MeshInstance3D[3];
    private readonly MeshInstance3D[] _indicators = new MeshInstance3D[3];
    private readonly Sprite3D[] _icons = new Sprite3D[3];
    [Export] public SpotLight3D Searchlight { get; set; }
    internal event Action<HelmButton> Command;
    internal bool Powered => Searchlight.Visible;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Searchlight);
        foreach (var key in Enum.GetValues<HelmButton>())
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
            var center = new Vector3(0, KeyHeight((HelmButton)i), CapFace);
            if (!eye.IsPositionInFrustum(pose * center)) continue;
            float top = eye.UnprojectPosition(pose * (center + Vector3.Up * HalfKeyPitch)).Y;
            float bottom = eye.UnprojectPosition(pose * (center + Vector3.Down * HalfKeyPitch)).Y;
            if (cursorY >= Mathf.Min(top,bottom) && cursorY < Mathf.Max(top,bottom)) return (HelmButton)i;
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
        if (key != HelmButton.Searchlight) _indicators[(int)key].Visible = travel > .5f;
    }

    internal float PadHeight(float pressure) => CapFace - CapTravel * pressure;

    internal string Instruction(HelmButton key, bool showButtonHints)
    {
        string action = key switch
        {
            HelmButton.Searchlight => Powered ? "关闭远光灯" : "打开远光灯",
            HelmButton.Sounding => "发出测深脉冲",
            HelmButton.Bearing => "切换测向目标岛",
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        return showButtonHints ? "左键 " + action + ReleaseHint : action;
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
