using Godot;
using System;
using System.Collections.Generic;

internal static class SteelJoints
{
    private const float PlateUp = 0.997f, ProbeClearance = 0.004f, BeadPitch = 0.017f;
    private const float MinPlateArea = 0.054f, MaxPlateArea = 1.1f, FlakesPerSquareMetre = 17;
    private static readonly Color Weld = new("#71665b");

    public static void Build(List<DetailFace> steel, List<DetailFace> coating, DetailOutput output, Random random)
    {
        foreach (var f in coating)
        {
            int count = Mathf.FloorToInt(f.Area*FlakesPerSquareMetre+random.NextSingle());
            for (int i=0;i<count;i++)
            {
                var p = f.Sample(random);
                float radius = Mathf.Lerp(0.013f,0.043f,random.NextSingle());
                output.Place(Sculpture.PaintFlake,p+f.Normal*0.001f,f.Normal,
                    new(radius,radius,radius*1.36f),random.NextSingle()*Mathf.Tau);
            }
        }
        var fasteners = new HashSet<Vector3I>();
        foreach (var plate in steel)
        {
            if (plate.Normal.Y < PlateUp || plate.Area < MinPlateArea || plate.Area > MaxPlateArea) continue;
            if (WeldMembers(plate,steel,output)) Fasten(plate,fasteners,output);
        }
    }

    private static bool WeldMembers(DetailFace plate, List<DetailFace> members, DetailOutput output)
    {
        bool joined = false;
        foreach (var member in members)
        {
            if (Mathf.Abs(member.Normal.Y)>0.8f) continue;
            if (!member.Section(Vector3.Up,plate.Centre.Y+ProbeClearance,out var a,out var b)) continue;
            if (!Clip(plate,ref a,ref b) || a.DistanceSquaredTo(b)<0.0001f) continue;
            Beads(a,b,member.Normal,output);
            joined = true;
        }
        return joined;
    }

    private static bool Clip(DetailFace face, ref Vector3 a, ref Vector3 b)
    {
        var direction = b-a;
        float enter=0, exit=1;
        bool valid = Inside(face.A,face.B,face.C,a,direction,ref enter,ref exit)
            && Inside(face.B,face.C,face.A,a,direction,ref enter,ref exit)
            && Inside(face.C,face.A,face.B,a,direction,ref enter,ref exit);
        b = a+direction*exit;
        a += direction*enter;
        return valid;
    }

    private static bool Inside(Vector3 p, Vector3 q, Vector3 opposite, Vector3 a, Vector3 dir, ref float enter, ref float exit)
    {
        var inward = (q-p).Cross(Vector3.Up);
        if (inward.Dot(opposite-p)<0) inward = -inward;
        float baseDistance = inward.Dot(a-p), rate = inward.Dot(dir);
        if (Mathf.Abs(rate)<0.000001f) return baseDistance>=0;
        float crossing = -baseDistance/rate;
        if (rate>0) enter = Mathf.Max(enter,crossing); else exit = Mathf.Min(exit,crossing);
        return enter<exit;
    }

    private static void Beads(Vector3 a, Vector3 b, Vector3 face, DetailOutput output)
    {
        int count = Mathf.Max(1,Mathf.CeilToInt(a.DistanceTo(b)/BeadPitch));
        for (int i=0;i<count;i++)
        {
            var start = a.Lerp(b,(float)i/count)+face*0.004f;
            var end = a.Lerp(b,(float)(i+1)/count)+face*0.004f;
            var crown = start.Lerp(end,0.36f)+(Vector3.Up+face)*0.0028f;
            output.Wire(start,crown,0.009f,Weld);
            output.Wire(crown,end,0.0075f,Weld.Darkened(0.08f));
        }
    }

    private static void Fasten(DetailFace face, HashSet<Vector3I> used, DetailOutput output)
    {
        foreach (var corner in new[]{face.A,face.B,face.C})
        {
            var key = (Vector3I)(corner*100).Round();
            if (!used.Add(key)) continue;
            var seat = corner.MoveToward(face.Centre,0.078f);
            output.Place(Sculpture.Rivet,seat,face.Normal,Vector3.One*0.031f);
        }
    }
}
