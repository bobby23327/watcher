using Godot;
using System;
using System.Collections.Generic;

public partial class RuntimeDebugConsole
{
    private const double OffshoreRiseStep = 0.5;
    private static readonly (SpecialWave Event, string Title)[] WaveEvents =
    [
        (SpecialWave.CleanupSet, "拍岸浪群"),
        (SpecialWave.RogueWave, "疯狗浪"),
        (SpecialWave.Clapotis, "驻波")
    ];

    private readonly Dictionary<SpecialWave, Button> _waveButtons = new();
    private SpinBox _offshoreRise;
    private CheckButton _squareSea;
    private Label _seaStatus;

    private void BuildSea(VBoxContainer page)
    {
        _seaStatus = AddReading(page, "SeaStatus");
        _offshoreRise = AddNumber(page, "OffshoreRise", "外海抬升", "m", Ocean.MaxOffshoreRiseM, OffshoreRiseStep);
        BindQuantity(_offshoreRise, AddSlider(page, "OffshoreRiseSlider"), value => Weather.OffshoreRiseMeters = (float)value,
            value => $"外海抬升 {value:0.0} m");
        Index(Page.Sea, _offshoreRise, "外海抬升", "海平面 离岸深度 水位");
        _squareSea = new CheckButton { Name = "SquareSea", Text = "方形海" };
        page.AddChild(_squareSea);
        _squareSea.Toggled += ToggleSquareSea;
        Index(Page.Sea, _squareSea, "方形海", "交叉浪 横浪 海况");
        page.AddChild(new HSeparator());
        foreach (var (wave, title) in WaveEvents)
        {
            var button = AddButton(page, wave.ToString(), $"触发{title}", () => ToggleSpecialWave(wave, title));
            _waveButtons.Add(wave, button);
            Index(Page.Sea, button, title, $"特殊浪 触发 停止 {wave}");
        }
    }

    private void ToggleSquareSea(bool enabled)
    {
        ApplyAction(enabled ? "已启用方形海" : "已关闭方形海", () => Weather.Sea.SquareSeaPreview = enabled);
        _squareSea.SetPressedNoSignal(Weather.Sea.SquareSeaPreview);
    }

    private void ToggleSpecialWave(SpecialWave wave, string title)
    {
        if (!CanApply()) return;
        var sea = Weather.Sea;
        if (sea.SpecialWaves.Active(wave))
        {
            sea.StopWave(wave);
            ShowAction($"已停止{title}");
        }
        else
        {
            StartSpecialWave(sea, wave, title);
        }
        RefreshSea();
    }

    private void StartSpecialWave(Ocean sea, SpecialWave wave, string title)
    {
        if (!sea.CanStartWave)
        {
            ShowAction($"当前海况无法触发{title}", failed: true);
            return;
        }
        if (GetViewport().GetCamera3D() is not Camera3D eye)
        {
            ShowAction("当前视口没有活动镜头", failed: true);
            return;
        }
        if (!sea.TryStartWave(wave, sea.WaveAim(eye), out var site))
        {
            ShowAction(WaveSiteError(wave), failed: true);
            return;
        }
        ShowAction($"已触发{title} · 站点海面坐标 X {site.Position.X:0.0} m  Z {site.Position.Y:0.0} m");
    }

    private static string WaveSiteError(SpecialWave wave) => wave switch
    {
        SpecialWave.CleanupSet => "当前水线没有连通的浅水沙岸",
        SpecialWave.RogueWave => "来浪方向没有足够深的开放水域",
        SpecialWave.Clapotis => "当前水线没有迎浪岩壁",
        _ => throw new ArgumentOutOfRangeException(nameof(wave), wave, "Unknown special wave.")
    };

    private void RefreshSea()
    {
        var sea = Weather.Sea;
        SetNumber(_offshoreRise, Weather.OffshoreRiseMeters);
        _squareSea.SetPressedNoSignal(sea.SquareSeaPreview);
        SetLabel(_seaStatus, sea.CanStartWave
            ? $"潮位 {sea.TideLevel:0.00} m · 以当前镜头瞄准浪点"
            : $"潮位 {sea.TideLevel:0.00} m · 当前海况不支持触发特殊浪");
        foreach (var (wave, title) in WaveEvents)
        {
            string text = sea.SpecialWaves.Active(wave)
                ? StopWaveLabel(wave, title, sea.SpecialWaves.Remaining(wave))
                : $"触发{title}";
            SetButtonText(_waveButtons[wave], text);
        }
    }

    private static string StopWaveLabel(SpecialWave wave, string title, float remaining)
    {
        if (wave == SpecialWave.RogueWave)
        {
            float focus = remaining - RogueWave.FocusLeadSeconds;
            return focus > 0 ? $"停止{title} · {focus:0}s 后聚焦" : $"停止{title} · 浪峰消散中";
        }
        return float.IsFinite(remaining) ? $"停止{title} · 余 {remaining:0}s" : $"停止{title} · 持续中";
    }
}
