using Godot;
using Watcher.Domain.Coast;

public partial class Ocean
{
    private static readonly StringName WakeTextureParameter = "launch_wake_field";
    private static readonly StringName WakeBoundsParameter = "launch_wake_bounds";
    private static readonly StringName WakeOffsetParameter = "launch_wake_torus_offset";
    private static readonly StringName BowStateParameter = "launch_bow";
    private static readonly StringName BowDirectionParameter = "launch_bow_direction";
    private Texture2D _displayedWakeField;
    private Vector4 _displayedWakeBounds, _displayedBow;
    private Vector2 _displayedWakeOffset, _displayedBowDirection;

    internal Vector2 SampleVoyageWakeCurrent(Vector2 worldXZ)
    {
        RequireVoyage();
        Vector2 local = ToCoastXZ(worldXZ);
        var current = _current.VelocityAt(new CoastXZ(new(local.X, local.Y)),
            new(_foamDriftHeading.X, _foamDriftHeading.Y), _waveClock, _weatherBlend.X);
        var world = _frame.ToWorldDirection(current);
        return new Vector2(world.X, world.Y) * ((1f - _weatherBlend.Y) * _pools.Attenuation(local));
    }

    internal void PresentVoyageWake(Texture2D field, Vector4 bounds, Vector2 offset)
    {
        RequireVoyage();
        if (field != _displayedWakeField)
        {
            _water.SetShaderParameter(WakeTextureParameter, field == null ? default(Variant) : field);
            _displayedWakeField = field;
        }
        if (bounds != _displayedWakeBounds)
        {
            _water.SetShaderParameter(WakeBoundsParameter, bounds);
            _displayedWakeBounds = bounds;
        }
        if (offset != _displayedWakeOffset)
        {
            _water.SetShaderParameter(WakeOffsetParameter, offset);
            _displayedWakeOffset = offset;
        }
    }

    internal void PresentVoyageBow(Vector4 bow, Vector2 direction)
    {
        RequireVoyage();
        if (bow != _displayedBow)
        {
            _water.SetShaderParameter(BowStateParameter, bow);
            _displayedBow = bow;
        }
        if (direction != _displayedBowDirection)
        {
            _water.SetShaderParameter(BowDirectionParameter, direction);
            _displayedBowDirection = direction;
        }
    }
}
