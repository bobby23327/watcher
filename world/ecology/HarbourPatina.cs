using Godot;
using System.IO;

internal static class HarbourPatina
{
    internal enum Substrate { Inert, CoatedSteel, Brass, Pile, Plank, Masonry }
    private enum Host { General, FloatingHull, SupplyQuay }

    internal static Substrate Finish(Texture2D pigment) => Path.GetFileNameWithoutExtension(pigment.ResourcePath) switch
    {
        "brass" => Substrate.Brass,
        "red" or "ivory" or "ochre" or "beam" or "teal" or "hardware" or "roof" => Substrate.CoatedSteel,
        "pile" => Substrate.Pile,
        "timber" => Substrate.Plank,
        "masonry" => Substrate.Masonry,
        _ => Substrate.Inert
    };

    internal static void BindHost(GeometryInstance3D geometry)
    {
        for (Node p = geometry; p != null; p = p.GetParent())
        {
            if (p is Buoy) { geometry.SetInstanceShaderParameter("salt_host", (int)Host.FloatingHull); return; }
            if (p.IsInGroup("detail_piles")) { geometry.SetInstanceShaderParameter("salt_host", (int)Host.SupplyQuay); return; }
            if (p is WatchStation) return;
        }
    }
}
