using Godot;
using System;
using System.Collections.Generic;

internal sealed class ContactDress
{
    private const float SampleSpan = 0.24f, GroundProbe = 0.047f, SeatingGap = 0.17f;
    private const float SkinOffset = 0.0025f, MaxToeDrop = 0.19f;
    private readonly Func<Vector3,float> _ground;
    private readonly CoastGround _ownCap;
    private readonly DetailOutput _out;
    private readonly Random _random;
    private readonly bool _footing;
    private readonly record struct Foot(Vector3 Heel, Vector3 Ridge, Vector3 Toe, Vector3 Top, float Moss, float Salt, float Damp);

    public ContactDress(Func<Vector3,float> ground, CoastGround own, DetailOutput output, Random random, CoastRole role)
    {
        _ground=ground; _ownCap=own; _out=output; _random=random; _footing=role==CoastRole.Foundation;
    }

    public void Wall(DetailFace face)
    {
        var n = face.Normal;
        if (Mathf.Abs(n.Y)>0.46f || n.IsZeroApprox()) return;
        var outward = new Vector3(n.X,0,n.Z).Normalized();
        var tangent = Vector3.Up.Cross(outward);
        float a = face.A.Dot(tangent), b = face.B.Dot(tangent), c = face.C.Dot(tangent);
        float lo = Mathf.Min(a,Mathf.Min(b,c)), hi = Mathf.Max(a,Mathf.Max(b,c));
        if (hi-lo < 0.008f) return;
        int count = Mathf.CeilToInt((hi-lo)/SampleSpan);
        Foot? previous = null;
        for (int i=0;i<=count;i++)
        {
            float t = Mathf.Lerp(0.0001f,0.9999f,(float)i/count);
            var next = Sample(face,tangent,outward,Mathf.Lerp(lo,hi,t));
            if (previous is Foot left && next is Foot right) Strip(left,right,outward);
            previous = next;
        }
    }

    private Foot? Sample(DetailFace f, Vector3 tangent, Vector3 outward, float plane)
    {
        if (!f.Section(tangent,plane,out var lo,out var hi)) return null;
        if (lo.Y>hi.Y) (lo,hi)=(hi,lo);
        if (hi.Y-lo.Y<0.0001f) return null;
        var middle = lo.Lerp(hi,0.5f);
        float terrain = _ground(middle+outward*GroundProbe);
        float bottom = Mathf.Min(f.A.Y,Mathf.Min(f.B.Y,f.C.Y));
        if (!float.IsFinite(terrain) || terrain>hi.Y || lo.Y-terrain>SeatingGap) return null;
        if (lo.Y>terrain+0.015f && lo.Y>bottom+0.016f) return null;
        var heel = AtHeight(lo,hi,Mathf.Clamp(terrain,lo.Y,hi.Y));
        float outside = _ownCap.Height(heel+outward*0.105f);
        if (outside>terrain+0.055f) return null;
        return Profile(heel,lo,hi,outward,terrain);
    }

    private Foot? Profile(Vector3 heel, Vector3 lo, Vector3 hi, Vector3 outward, float terrain)
    {
        float patch = Field(heel), salt = Mathf.SmoothStep(0.63f,0.88f,patch);
        float moss = Mathf.SmoothStep(0.26f,0.72f,1-patch);
        float width = (_footing ? 0.18f : 0.26f)*(0.54f+0.85f*patch);
        var toe = heel+outward*width;
        float height = _ground(toe);
        if (!float.IsFinite(height) || Mathf.Abs(height-terrain)>MaxToeDrop) return null;
        toe.Y = height-0.009f;
        var ridge = heel.Lerp(toe,0.37f);
        ridge.Y = Mathf.Max(heel.Y,Mathf.Lerp(terrain,height,0.37f))+0.017f+moss*0.024f;
        float rise = 0.09f+0.27f*patch;
        var top = AtHeight(lo,hi,Mathf.Min(terrain+rise,hi.Y));
        return new(heel,ridge,toe,top,moss,salt,Mathf.Clamp((top.Y-terrain)/rise,0,1));
    }

    private void Strip(Foot a, Foot b, Vector3 outward)
    {
        if (Mathf.Abs(a.Toe.Y-b.Toe.Y)>MaxToeDrop) return;
        var s = _out.Surface(DetailLayer.Skirt,a.Heel);
        Color Pigment(Foot f,float wet,float mask) => new(wet,f.Moss*mask,f.Salt*mask,1);
        var ca = Pigment(a,0.86f,1); var cb = Pigment(b,0.86f,1);
        s.Quad(a.Heel,b.Heel,b.Ridge,a.Ridge,ca,cb,cb,ca,Vector3.Up);
        s.Quad(a.Ridge,b.Ridge,b.Toe,a.Toe,ca,cb,Pigment(b,0.46f,0.15f),Pigment(a,0.46f,0.15f),Vector3.Up);
        var d = _out.Surface(DetailLayer.Damp,a.Heel);
        var offset = outward*SkinOffset;
        Color Rim(Foot f) => new(0.9f,0,f.Salt*0.55f,0.80f*(1-f.Damp));
        d.Quad(a.Heel+offset,b.Heel+offset,b.Top+offset,a.Top+offset,
            new(1,0,0,0.80f),new(1,0,0,0.80f),Rim(b),Rim(a),outward);
        Deposits(a,b,outward);
    }

    private void Deposits(Foot a, Foot b, Vector3 outward)
    {
        float span = a.Ridge.DistanceTo(b.Ridge);
        int count = Mathf.FloorToInt(span*15+_random.NextSingle());
        for (int i=0;i<count;i++)
        {
            float t = _random.NextSingle();
            var root = a.Ridge.Lerp(b.Ridge,t).Lerp(a.Toe.Lerp(b.Toe,t),_random.NextSingle()*0.67f);
            var kind = a.Salt>0.6f ? Sculpture.Salt : a.Moss>0.55f ? Sculpture.Moss : Sculpture.Gravel;
            float size = Mathf.Lerp(0.016f,kind==Sculpture.Moss ? 0.084f : 0.047f,_random.NextSingle());
            _out.Place(kind,root,Vector3.Up,new(size*1.4f,size,size),_random.NextSingle()*Mathf.Tau);
        }
        if (_random.NextSingle()<span*0.22f) Puddle(a.Toe.Lerp(b.Toe,0.5f)+outward*0.14f);
    }

    private void Puddle(Vector3 centre)
    {
        const int sides = 11;
        float floor = _ground(centre);
        if (!float.IsFinite(floor) || _ownCap.Height(centre)>floor+0.01f) return;
        Span<Vector3> rim = stackalloc Vector3[sides];
        for (int i=0;i<sides;i++)
        {
            var angle = Vector2.FromAngle(i*Mathf.Tau/sides);
            float size = 0.78f+0.26f*_random.NextSingle();
            var edge = centre+new Vector3(angle.X*0.19f,0,angle.Y*0.11f)*size;
            float ground = _ground(edge);
            if (!float.IsFinite(ground) || Mathf.Abs(ground-floor)>0.017f || _ownCap.Height(edge)>floor+0.018f) return;
            rim[i]=edge with { Y=ground };
        }
        Basin(centre with { Y=floor+0.019f },rim);
    }

    private void Basin(Vector3 water, Span<Vector3> rim)
    {
        var mud = _out.Surface(DetailLayer.Skirt,water);
        var pool = _out.Surface(DetailLayer.Puddle,water);
        var silt = new Color(0.94f,0.12f,0,1); var sheen = new Color(1,0,0,0.91f);
        for (int i=0;i<rim.Length;i++)
        {
            var a = rim[i]; var b = rim[(i+1)%rim.Length];
            var innerA = water.Lerp(a,0.83f) with { Y=water.Y };
            var innerB = water.Lerp(b,0.83f) with { Y=water.Y };
            var lipA = a with { Y=water.Y+0.006f }; var lipB = b with { Y=water.Y+0.006f };
            mud.Quad(innerA,innerB,lipB,lipA,silt,silt,silt,silt,Vector3.Up);
            mud.Quad(lipA,lipB,water.Lerp(b,1.26f) with {Y=b.Y-0.003f},water.Lerp(a,1.26f) with {Y=a.Y-0.003f},
                silt,silt,silt,silt,Vector3.Up);
            pool.Triangle(water,innerA,innerB,sheen,sheen,sheen,Vector3.Up);
        }
    }

    private static float Field(Vector3 p) => 0.5f+0.29f*Mathf.Sin(2.38f*p.X+0.91f*p.Z)
        +0.15f*Mathf.Sin(3.16f*p.Z-1.87f*p.X)+0.06f*Mathf.Sin(11.7f*p.X+6.4f*p.Z);
    private static Vector3 AtHeight(Vector3 lo, Vector3 hi,float y) => lo.Lerp(hi,(y-lo.Y)/(hi.Y-lo.Y));
}
