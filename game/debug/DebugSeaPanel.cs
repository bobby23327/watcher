using Godot;
using System;
using System.Collections.Generic;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel(Weather weather, DebugPanelActions actions)
{
    internal static readonly DebugPanelId Id = new("Sea");
    private const double OffshoreRiseStep = 0.5;
    private const string AimHint = "以当前镜头瞄准浪点";
    private static readonly (SpecialWave Event, string Title)[] WaveEvents =
    [
        (SpecialWave.CleanupSet, "拍岸浪群"),
        (SpecialWave.RogueWave, "疯狗浪"),
        (SpecialWave.Clapotis, "驻波")
    ];

    private Ocean Sea => weather.Sea;
    private readonly Dictionary<SpecialWave, Button> _waveButtons = new();
    private SpinBox _offshoreRise;
    private CheckButton _squareSea;
    private Label _seaStatus, _waveStatus, _waveFailure;

    internal static DebugPanelDefinition Register(Weather weather, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Environment, "海况", DebugPanelAccess.LiveWorld,
            SearchEntries(), body => new DebugSeaPanel(weather, actions).Build(body));

    private static DebugSearchEntry[] SearchEntries()
    {
        var entries = new List<DebugSearchEntry>
        {
            new("OffshoreRise", "外海抬升", "海平面 离岸深度 水位"),
            new("SquareSea", "方形海", "交叉浪 横浪 海况"),
            new("SeaStatus", "潮位", "潮汐 水位 tide")
        };
        foreach (var (wave, title) in WaveEvents)
            entries.Add(new(wave.ToString(), title, $"特殊浪 触发 停止 {wave}"));
        AddHillSearchEntries(entries);
        AddWhirlpoolSearchEntries(entries);
        return entries.ToArray();
    }

    private DebugPanelView Build(VBoxContainer body)
    {
        BuildSeaLevel(AddSection(body, "水位与海面"));
        BuildHillSection(AddSection(body, "外海水丘"));
        BuildWhirlpoolSection(AddSection(body, "海面漩涡"));
        BuildWaves(AddSection(body, "特殊浪"));
        return new(body, Refresh, () => Dismiss(_hillView.GetPopup()));
    }

    private void BuildSeaLevel(VBoxContainer section)
    {
        _seaStatus = AddReading(section, "SeaStatus");
        _offshoreRise = AddNumber(section, "OffshoreRise", "外海抬升", "m", Ocean.MaxOffshoreRiseM, OffshoreRiseStep);
        BindQuantity(_offshoreRise, AddSlider(section, "OffshoreRiseSlider"), actions,
            value => weather.OffshoreRiseMeters = (float)value, value => $"外海抬升 {value:0.0} m");
        _squareSea = new CheckButton { Name = "SquareSea", Text = "方形海" };
        section.AddChild(_squareSea);
        _squareSea.Toggled += ToggleSquareSea;
    }

    private void BuildWaves(VBoxContainer section)
    {
        _waveStatus = AddReading(section, "WaveAvailability");
        foreach (var (wave, title) in WaveEvents)
        {
            var button = AddButton(section, wave.ToString(), $"触发{title}", () => ToggleSpecialWave(wave, title));
            _waveButtons.Add(wave, button);
        }
        _waveFailure = AddReading(section, "WaveFailure", variant: "DebugWarning", wrap: true);
        _waveFailure.Hide();
    }

    private void ToggleSquareSea(bool enabled)
    {
        actions.Apply(enabled ? "已启用方形海" : "已关闭方形海", () => Sea.SquareSeaPreview = enabled);
        _squareSea.SetPressedNoSignal(Sea.SquareSeaPreview);
    }

    private void ToggleSpecialWave(SpecialWave wave, string title)
    {
        if (!actions.CanApply()) return;
        _waveFailure.Hide();
        if (Sea.SpecialWaves.Active(wave))
        {
            Sea.StopWave(wave);
            actions.Report($"已停止{title}");
        }
        else StartSpecialWave(wave, title);
        Refresh();
    }

    private void StartSpecialWave(SpecialWave wave, string title)
    {
        if (!Sea.CanStartWave)
        {
            ReportWaveFailure($"当前海况无法触发{title}");
            return;
        }
        if (Sea.GetViewport().GetCamera3D() is not Camera3D eye)
        {
            ReportWaveFailure("当前视口没有活动镜头");
            return;
        }
        if (!Sea.TryStartWave(wave, Sea.WaveAim(eye), out var site))
        {
            ReportWaveFailure(WaveSiteError(wave));
            return;
        }
        actions.Report($"已触发{title} · 站点海面坐标 X {site.Position.X:0.0} m  Z {site.Position.Y:0.0} m");
    }

    private void ReportWaveFailure(string message)
    {
        SetLabel(_waveFailure, message);
        _waveFailure.Show();
        actions.Report(message, failed: true);
    }

    private static string WaveSiteError(SpecialWave wave) => wave switch
    {
        SpecialWave.CleanupSet => "当前水线没有连通的浅水沙岸",
        SpecialWave.RogueWave => "来浪方向没有足够深的开放水域",
        SpecialWave.Clapotis => "当前水线没有迎浪岩壁",
        _ => throw new ArgumentOutOfRangeException(nameof(wave), wave, "Unknown special wave.")
    };

    private void Refresh()
    {
        SetNumber(_offshoreRise, weather.OffshoreRiseMeters);
        _squareSea.SetPressedNoSignal(Sea.SquareSeaPreview);
        SetLabel(_seaStatus, $"潮位 {Sea.TideLevel:0.00} m");
        RefreshHills();
        RefreshWhirlpools();
        bool available = Sea.CanStartWave;
        _waveStatus.ThemeTypeVariation = available ? "DebugSecondary" : "DebugWarning";
        SetLabel(_waveStatus, available ? AimHint : "当前海况不支持触发特殊浪");
        foreach (var (wave, title) in WaveEvents)
        {
            bool active = Sea.SpecialWaves.Active(wave);
            var button = _waveButtons[wave];
            button.Disabled = !active && !available;
            SetButtonText(button, active ? StopWaveLabel(wave, title, Sea.SpecialWaves.Remaining(wave)) : $"触发{title}");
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
