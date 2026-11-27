using Godot;
using System;

internal enum HelmButton { Searchlight, Sounding, Bearing }

public partial class HelmPanel : Node3D
{
    private const float HalfKeyPitch = .060f;
    private const float CapTravel = .008f;
    private const float CapFace = .035f;
    private const string ReleaseHint = "  ·  松开空格 返回驾驶";
    private static readonly Color LegendGlow = new(.49f,.78f,.67f);
    private static readonly Color FocusGlow = new(.91f,1f,.84f);
    private readonly MeshInstance3D[] _caps = new MeshInstance3D[3];
    private readonly MeshInstance3D[] _indicators = new MeshInstance3D[3];
    private readonly Label3D[] _legends = new Label3D[3];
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
            var legend = GetNode<Label3D>($"{key}/Legend");
            legend.Text = key switch
            {
                HelmButton.Searchlight => "远光",
                HelmButton.Sounding => "测深",
                HelmButton.Bearing => "测向",
                _ => throw new ArgumentOutOfRangeException(nameof(key)),
            };
            legend.Modulate = LegendGlow;
            _legends[(int)key] = legend;
        }
        _indicators[(int)HelmButton.Searchlight].Visible = Powered;
    }

    internal float KeyX(HelmButton key) => _caps[(int)key].GetParent<Node3D>().Position.X;

    internal HelmButton? KeyAt(Camera3D eye, float cursorX)
    {
        var pose = GetGlobalTransformInterpolated();
        for (int i = 0; i < _caps.Length; i++)
        {
            var center = new Vector3(KeyX((HelmButton)i), 0, CapFace);
            if (!eye.IsPositionInFrustum(pose * center)) continue;
            float a = eye.UnprojectPosition(pose * (center + Vector3.Left * HalfKeyPitch)).X;
            float b = eye.UnprojectPosition(pose * (center + Vector3.Right * HalfKeyPitch)).X;
            if (cursorX >= Mathf.Min(a,b) && cursorX < Mathf.Max(a,b)) return (HelmButton)i;
        }
        return null;
    }

    internal void Highlight(HelmButton? key)
    {
        for (int i = 0; i < _legends.Length; i++)
            _legends[i].Modulate = (HelmButton)i == key ? FocusGlow : LegendGlow;
    }

    internal void Depress(HelmButton key, float travel)
    {
        _caps[(int)key].Position = new(0,0,.025f - CapTravel * travel);
        if (key != HelmButton.Searchlight) _indicators[(int)key].Visible = travel > .5f;
    }

    internal float PadHeight(float pressure) => CapFace - CapTravel * pressure;

    internal string Instruction(HelmButton key) => key switch
    {
        HelmButton.Searchlight => Powered ? "左键 关闭远光灯" + ReleaseHint : "左键 打开远光灯" + ReleaseHint,
        HelmButton.Sounding => "左键 发出测深脉冲" + ReleaseHint,
        HelmButton.Bearing => "左键 切换测向目标岛" + ReleaseHint,
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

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
