using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class RainSurfaceProfile : Resource
{
    [Export] public Shader ConvertedFinish { get; set; }
    [Export] public Shader[] WetShaders { get; set; } = [];
    [Export] public RainFinish[] Finishes { get; set; } = [];

    internal Dictionary<Texture2D, float> IndexPigments()
    {
        ArgumentNullException.ThrowIfNull(ConvertedFinish);
        var pigments = new Dictionary<Texture2D, float>();
        foreach (var finish in Finishes)
        {
            if (finish == null || !float.IsFinite(finish.Absorbency) || finish.Absorbency is < 0 or > 1)
                throw new InvalidOperationException($"Invalid rain absorbency at {ResourcePath}.");
            foreach (var pigment in finish.Pigments)
                if (pigment == null || !pigments.TryAdd(pigment, finish.Absorbency))
                    throw new InvalidOperationException($"Missing or duplicate rain pigment at {ResourcePath}.");
        }
        return pigments;
    }
}
