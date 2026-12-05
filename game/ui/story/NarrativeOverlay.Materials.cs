using Godot;

internal partial class NarrativeOverlay
{
    private void BindInk()
    {
        _ink.Configure(InkModalConfig.HudCaption, _message, animateContentOffset: false);
        _ink.SetQuality(_inkQuality);
        _sideInk.Configure(InkModalConfig.HudSideNotice, null, animateContentOffset: false);
        _sideInk.SetQuality(_inkQuality);
        SyncInkAppearance();
    }

    private void SyncInkAppearance()
    {
        _ink?.SetAppearance(EffectiveCaptionInkOpacity(), !_motion, _reduceFlashes);
        _sideInk?.SetAppearance(_inkOpacity, !_motion, _reduceFlashes);
    }

    private void PresentCaptionInk(bool restarted)
    {
        if (_captionAppearance.BackgroundOpacity <= 0f)
        {
            _ink.ResetImmediate();
            _message.Modulate = Colors.White;
            return;
        }
        _ink.SetAppearance(EffectiveCaptionInkOpacity(), !_motion, _reduceFlashes);
        _ink.SetQuality(_inkQuality);
        _ink.SetWind(_wind, _wind.Length());
        if (restarted || !_ink.IsOpenOrOpening)
            _ink.OpenModal(_backingFrame, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
        UpdateTextDrift();
    }

    private void PresentSideInk(bool restarted)
    {
        if (_activeSideNotice is not { } notice) return;
        var theme = notice.Kind == SideNoticeKind.LogEntry ? InkThemePreset.Frost : InkThemePreset.Abyssal;
        _sideInk.SetAppearance(_inkOpacity, !_motion, _reduceFlashes);
        _sideInk.SetQuality(_inkQuality);
        _sideInk.SetWind(_wind, _wind.Length());
        if (restarted || !_sideInk.IsOpenOrOpening)
            _sideInk.OpenModal(_sideBacking, new InkOpenOptions(Theme: theme));
        else
            _sideInk.SetTheme(theme);
    }

    private void UpdateTextDrift()
    {
        float drift = _captionShown && _motion && !_stableText
            ? Mathf.Sin(_captionTimeVisible * CaptionDriftRate) * CaptionDriftPixels * (1f - _integrity)
            : 0f;
        _body.Position = _bodyOrigin + new Vector2(drift, 0f);
    }
}
