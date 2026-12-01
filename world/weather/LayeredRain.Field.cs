using Godot;

public partial class LayeredRain
{
    private RainFieldMaterials _fieldMaterials;
    private ShaderMaterial _fieldSky, _fieldBeam;

    internal void PublishRainField(ShaderMaterial sky, WeatherRainField field)
    {
        if (_fieldMaterials == null)
        {
            _fieldMaterials = new();
            _fieldMaterials.Bind(_midStreaks);
            _fieldMaterials.Bind(_nearStreaks);
            _fieldMaterials.Bind(_bands);
        }
        UpdateFieldReceiver(ref _fieldSky, sky);
        UpdateFieldReceiver(ref _fieldBeam, _beam);
        _fieldMaterials.Publish(field);
    }

    private void UpdateFieldReceiver(ref ShaderMaterial current, ShaderMaterial receiver)
    {
        if (current == receiver) return;
        if (current != null) _fieldMaterials.Unbind(current);
        current = receiver;
        if (current != null) _fieldMaterials.Bind(current);
    }

    internal void ClearRainField()
    {
        _fieldMaterials?.Clear();
        _fieldMaterials = null;
        _fieldSky = _fieldBeam = null;
    }

    internal void SetFieldRainRate(float rate, bool visibleNearby)
    {
        _uniformRate = null;
        SetDropRate(rate);
        _curtain.Visible = visibleNearby;
        Visible = rate > 0f || visibleNearby;
    }
}
