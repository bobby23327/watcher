using Godot;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal enum RigFabric { Cord, Windsock, Tarpaulin }

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct StormSpan(Vector4 Start, Vector4 End, Vector4 Profile, Vector4 Across)
{
    internal Vector3 A => new(Start.X, Start.Y, Start.Z);
    internal Vector3 B => new(End.X, End.Y, End.Z);
    internal Vector3 CrossAxis => new(Across.X, Across.Y, Across.Z);
    internal RigFabric Fabric => (RigFabric)(int)Profile.W;
    internal Vector3 Rest(float t) => A.Lerp(B,t) - Vector3.Up * (4 * t * (1-t) * Profile.Z);
    internal float Width(float t) => Mathf.Lerp(Profile.X, Profile.Y, t);
}

internal sealed class StormRigSurvey
{
    private readonly Node3D _root;
    private readonly List<StormSpan> _spans = new();
    internal StormSpan[] Spans { get; }
    internal Vector3[] Samples { get; } = new Vector3[4];

    internal StormRigSurvey(Node3D root, WatchStation station)
    {
        _root = root;
        var tower = station.GetNode<Node3D>("LighthouseSite/Lighthouse");
        var mast = station.GetNode<Node3D>("Instruments/CalibrationNeedle");
        var quay = station.GetNode<Node3D>("Harbour/SupplyJetty");
        var yard = station.GetNode<Node3D>("Harbour/DieselStation/Clothesline");
        Add(0,tower,new(0,17.5f,0),new(4.49f,12.06f,0),0.032f,0.032f,0.08f);
        Add(0,tower,new(0,17.5f,0),new(-4.49f,12.06f,0),0.032f,0.032f,0.08f);
        Add(1,mast,new(0.8f,13.6f,0.8f),new(1.87f,0.55f,1.87f),0.026f,0.026f,0.11f);
        Add(1,mast,new(-0.8f,13.6f,0.8f),new(-1.87f,0.55f,1.87f),0.026f,0.026f,0.11f);
        Add(1,mast,new(0.74f,14.12f,0),new(0.74f,15.48f,0.15f),0.036f,0.015f,0,RigFabric.Cord,false);
        Add(1,mast,new(2.01f,13.29f,0),new(2.14f,12.04f,0),0.32f,0.12f,0,RigFabric.Windsock,false);
        Add(2,quay,quay.GetNode<Marker3D>("SpringEye").Position,
            quay.GetNode<Marker3D>("SpringEnd").Position,0.068f,0.068f,0.36f);
        Add(3,yard,new(-5.14f,2.6f,1.62f),new(-4.95f,1.75f,1.63f),0.43f,0.34f,0,RigFabric.Tarpaulin,false);
        Spans = _spans.ToArray();
    }

    private void Add(int group, Node3D anchor, Vector3 start, Vector3 end, float width, float tip,
        float sag, RigFabric fabric = RigFabric.Cord, bool fixedEnd = true)
    {
        var a = _root.ToLocal(anchor.ToGlobal(start));
        var b = _root.ToLocal(anchor.ToGlobal(end));
        var chord = (b-a).Normalized();
        var axis = (Mathf.Abs(chord.Dot(Vector3.Up)) > 0.9f ? Vector3.Right : Vector3.Up).Cross(chord).Normalized();
        Samples[group] = (a+b)*0.5f;
        _spans.Add(new(new(a.X,a.Y,a.Z,fixedEnd ? 1 : 0),new(b.X,b.Y,b.Z,0),
            new(width,tip,sag,(int)fabric),new(axis.X,axis.Y,axis.Z,group)));
    }

    internal ArrayMesh Mesh()
    {
        using var surface = new SurfaceTool();
        surface.Begin(Godot.Mesh.PrimitiveType.Triangles);
        for (int row = 0; row < Spans.Length; row++) AddStrip(surface, Spans[row], row);
        surface.Index();
        return surface.Commit();
    }

    private static void AddStrip(SurfaceTool surface, StormSpan span, int row)
    {
        int sides = span.Fabric == RigFabric.Tarpaulin ? 1 : 8;
        for (int i = 0; i < 15; i++)
        for (int side = 0; side < sides; side++)
        {
            Emit(surface,span,row,i,side,sides);
            Emit(surface,span,row,i+1,side,sides);
            Emit(surface,span,row,i+1,side+1,sides);
            Emit(surface,span,row,i,side,sides);
            Emit(surface,span,row,i+1,side+1,sides);
            Emit(surface,span,row,i,side+1,sides);
        }
    }

    private static void Emit(SurfaceTool surface, StormSpan span, int row, int i, int side, int sides)
    {
        float t = i/15f, v = (float)side/sides;
        var normal = (span.B-span.A).Normalized().Cross(span.CrossAxis).Normalized();
        var radial = span.CrossAxis * Mathf.Cos(v*Mathf.Tau) + normal * Mathf.Sin(v*Mathf.Tau);
        bool flat = span.Fabric == RigFabric.Tarpaulin;
        var offset = flat ? span.CrossAxis * (v-0.5f) : radial*0.5f;
        surface.SetNormal(flat ? normal : radial);
        surface.SetUV(new(t,v));
        surface.SetUV2(new(row,(float)span.Fabric));
        surface.AddVertex(span.Rest(t) + offset * span.Width(t));
    }
}
