using Godot;
using System;

public partial class DaylightAuditProfile : Node
{
    public void Configure(Weather weather, string profile)
    {
        var air = weather.GetNode<MaritimeLight>("MaritimeAir");
        switch (profile)
        {
            case "reference":
                return;
            case "reflectance":
                weather.SkyReflectionQuality = SeaSkyReflection.ReflectionQuality.StaggeredGgx;
                return;
            case "lightning":
                air.SheetLightningShadows = MaritimeLight.FlashShadowMode.SingleCascade;
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unknown daylight audit profile.");
        }
    }
}
