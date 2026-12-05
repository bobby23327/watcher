using Godot;

internal partial class NarrativeOverlay
{
    private void BindInk()
    {
        _ink.Configure(InkModalConfig.HudCaption, _message, animateContentOffset: false);
        _ink.SetQuality(_inkQuality);
        _ink.SetAppearance(EffectiveInkOpacity(), !_motion, _reduceFlashes);
    }

    private void PresentInk(bool restarted)
    {
        bool showInk = _shown == Content.Note || _captionAppearance.BackgroundOpacity > 0f;
        if (!showInk)
        {
            _ink.ResetImmediate();
            _message.Modulate = Colors.White;
            return;
        }
        var theme = _shown == Content.Note ? InkThemePreset.Frost : InkThemePreset.Abyssal;
        _ink.SetAppearance(EffectiveInkOpacity(), !_motion, _reduceFlashes);
        _ink.SetQuality(_inkQuality);
        _ink.SetWind(_wind, _wind.Length());
        if (restarted || !_ink.IsOpenOrOpening)
        {
            _ink.OpenModal(_backingFrame, new InkOpenOptions(Theme: theme));
            if (_shown == Content.Note && _motion) _ink.TriggerBurst();
        }
        else
        {
            _ink.SetTheme(theme);
        }
        UpdateTextDrift();
    }

    private void UpdateTextDrift()
    {
        float drift = _shown == Content.Caption && _motion && !_stableText
            ? Mathf.Sin(_timeVisible * CaptionDriftRate) * CaptionDriftPixels * (1f - _integrity)
            : 0f;
        _body.Position = _bodyOrigin + new Vector2(drift, 0f);
    }
}
