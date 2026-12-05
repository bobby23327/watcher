using Godot;

/// <summary>
/// Pause menu CanvasLayer (Layer 6) paired with an independent Layer 5 InkModalController
/// so closing back to patrol immediately hides interactive controls and returns gameplay control
/// while the deep-sea ink scroll dissolves asynchronously over 0.65s easeInQuart.
/// </summary>
public partial class PatrolMenu : CanvasLayer
{
    private const int InkBackdropLayer = 5;
    private Main _patrol;
    private CanvasLayer _inkLayer;
    private InkModalController _ink;
    private Control _card;
    private Control _content;
    private bool _open;

    internal InkModalController Ink => _ink;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _patrol = GetParentOrNull<Main>();
        _card = GetNodeOrNull<Control>("Menu/Card");
        _content = GetNodeOrNull<Control>("Menu/Card/Padding");
        EnsureInkLayer();
    }

    private void EnsureInkLayer()
    {
        if (_ink != null || _card == null) return;
        _inkLayer = new CanvasLayer { Name = "PauseInkLayer", Layer = InkBackdropLayer, ProcessMode = ProcessModeEnum.Always };
        AddChild(_inkLayer);
        _ink = new InkModalController { Name = "PauseInk" };
        _inkLayer.AddChild(_ink);
        _ink.Configure(InkModalConfig.FloatingPanel, _content, animateContentOffset: true);
    }

    internal void OpenMenu(UiPreferences preferences, InkQualityTier quality, Vector2 wind, float gale)
    {
        EnsureInkLayer();
        Visible = true;
        _open = true;
        if (_ink == null) return;
        _ink.SetQuality(quality);
        _ink.SetWind(wind, gale);
        _ink.SetAppearance(preferences.InkOpacity, !preferences.AnimateInterface, preferences.ReduceFlashes);
        _ink.OpenModal(_card, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
    }

    internal void CloseMenu(bool immediate = false)
    {
        Visible = false;
        if (!_open) return;
        _open = false;
        if (_ink == null) return;
        if (immediate) _ink.ResetImmediate();
        else _ink.CloseModal();
    }

    internal void ApplyPreferences(UiPreferences preferences) =>
        _ink?.SetAppearance(preferences.InkOpacity, !preferences.AnimateInterface, preferences.ReduceFlashes);

    internal void SetQuality(InkQualityTier quality) => _ink?.SetQuality(quality);

    internal void SetWind(Vector2 wind, float gale) => _ink?.SetWind(wind, gale);

    public override void _Input(InputEvent input) => _patrol?.RoutePatrolInput(input);
}
