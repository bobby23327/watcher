using Godot;
using System;
using System.Collections.Generic;

internal static class PileGrowth
{
    private const float SwashTop = 1.12f, SwashBottom = -0.95f, ColoniesPerSquareMetre = 9;
    private const float BindingAboveDatum = 0.91f, WireRadius = 0.009f, CoilPitch = 0.027f;
    private const int BindingTurns = 3;
    private static readonly Color Rust = new("#794b33");

    public static void Build(List<DetailFace> timber, DetailOutput output, Random random, float datum)
    {
        foreach (var face in timber)
        {
            var n = face.Normal;
            if (Mathf.Abs(n.Y)>0.65f || Mathf.Min(face.A.Y,Mathf.Min(face.B.Y,face.C.Y))>datum+SwashTop) continue;
            int clusters = Mathf.FloorToInt(face.Area*ColoniesPerSquareMetre+random.NextSingle());
            for (int i=0;i<clusters;i++) Colony(face,n,output,random,datum);
            for (int turn=0;turn<BindingTurns;turn++) Bind(face,n,output,datum+BindingAboveDatum+turn*CoilPitch,turn);
        }
    }

    private static void Colony(DetailFace face, Vector3 normal, DetailOutput output, Random random, float datum)
    {
        var centre = face.Sample(random);
        float elevation = centre.Y-datum;
        if (elevation < SwashBottom || elevation > SwashTop) return;
        const float colonySpread = 0.105f;
        int shells = random.Next(5,12);
        for (int i=0;i<shells;i++)
        {
            var neighbour = face.Sample(random);
            var root = centre.MoveToward(neighbour,colonySpread*random.NextSingle());
            if (root.Y > datum+SwashTop || root.Y < datum+SwashBottom) continue;
            float radius = Mathf.Lerp(0.018f,0.049f,random.NextSingle());
            output.Place(Sculpture.Barnacle,root,normal,Vector3.One*radius,random.NextSingle()*Mathf.Tau);
        }
        if (elevation > 0.49f || random.NextSingle()>0.26f) return;
        int fronds = random.Next(2,5);
        for (int i=0;i<fronds;i++)
        {
            float length = Mathf.Lerp(0.32f,0.92f,random.NextSingle());
            output.Place(Sculpture.Kelp,centre+normal*0.008f,normal,new(length*0.76f,length,length),
                Mathf.Lerp(-0.31f,0.31f,random.NextSingle()));
        }
    }

    private static void Bind(DetailFace face, Vector3 normal, DetailOutput output, float height, int turn)
    {
        if (!face.Section(Vector3.Up,height,out var a,out var b)) return;
        // Ends of adjacent facets overlap across a mitre so the binding encloses a non-circular pile.
        var outward = normal*WireRadius*0.68f;
        var overlap = (b-a).Normalized()*WireRadius*0.39f;
        output.Wire(a+outward-overlap,b+outward+overlap,WireRadius,Rust.Lightened(turn*0.035f));
    }
}
