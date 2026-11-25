using Godot;
using System;
using System.Linq;

public partial class CoastCircuitSites : RefCounted
{
    private const float OpposedBearingDegrees = 180f;
    private const float GaleMetersPerSecond = 19f;

    public void SetCase(WatchStation station, bool night)
    {
        ArgumentNullException.ThrowIfNull(station);
        var weather = station.Ocean;
        float from = weather.TargetConditions.WindFromDegrees + (night ? OpposedBearingDegrees : 0f);
        weather.SetConditions(new AirConditions(Mathf.PosMod(from, 360), GaleMetersPerSecond, weather.TargetConditions.RainRate));
        if (station.Clock.SetHour(night ? 2.75 : 15.0) != Error.Ok)
            throw new InvalidOperationException("Cannot set the patrol hour.");
    }

    public Godot.Collections.Array<Godot.Collections.Dictionary> Route(Ocean sea)
    {
        ArgumentNullException.ThrowIfNull(sea);
        var rows = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        var material = (ShaderMaterial)sea.MaterialOverride;
        Vector2 wind = material.GetShaderParameter("ocean_wind").AsVector2().Normalized();
        Vector2 swell = material.GetShaderParameter("shore_wave_heading").AsVector2().Normalized();
        foreach (var cell in sea.ImpactCells.OrderBy(c => Mathf.Atan2(c.Position.Y, c.Position.X)))
        {
            var p = cell.Position;
            rows.Add(new Godot.Collections.Dictionary {
                ["id"] = rows.Count, ["p"] = p, ["outward"] = cell.Outward, ["kind"] = cell.Kind.ToString().ToLowerInvariant(),
                ["islet"] = cell.IsletCenter.HasValue, ["sector"] = (p.Y < 0 ? "N" : "S") + (p.X < 0 ? "W" : "E"),
                ["transmission"] = sea.SwellTransmissionAt(p), ["wind_fetch"] = sea.TerrainSurvey.WindExposure(p, wind),
                ["swell_incidence"] = -swell.Dot(cell.Outward), ["wind"] = wind, ["swell"] = swell,
            });
        }
        if (rows.Count == 0) throw new InvalidOperationException("The production tide has no coastal sites.");
        return rows;
    }
}
