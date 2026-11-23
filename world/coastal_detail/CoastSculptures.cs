using Godot;
using System;

internal enum Sculpture { Rivet, PaintFlake, Barnacle, Kelp, Gravel, Shale, Moss, Salt }

internal static class CoastSculptures
{
    private const int ShellPlates = 9, RivetFacets = 10, SplinterFacets = 7, BladeFolds = 7;
    private static readonly Color Iron = new("#655146"), Oxide = new("#844d32"), Ochre = new("#bc8643");
    private static readonly Color Shell = new("#b9b39a"), Throat = new("#45423b"), Alga = new("#495331");

    public static ArrayMesh Make(Sculpture kind)
    {
        var s = new DetailSurface();
        switch (kind)
        {
            case Sculpture.Rivet: Head(s); break;
            case Sculpture.Barnacle: ShellWall(s); break;
            case Sculpture.PaintFlake: Flake(s); break;
            case Sculpture.Kelp: Blade(s); break;
            case Sculpture.Gravel: Stone(s, new("#54595a"), 0.64f, 0.16f); break;
            case Sculpture.Shale: Stone(s, new("#69685d"), 0.32f, 0.49f); break;
            case Sculpture.Moss: Stone(s, new("#58603b"), 0.54f, 0.78f); break;
            case Sculpture.Salt: Stone(s, new("#bdb9a8"), 0.68f, 0.32f); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        return s.Build();
    }

    private static Vector3 Rim(int i, int sides, float radius, float height, float phase = 0)
    {
        float a = Mathf.Tau * i / sides + phase;
        return new(radius * Mathf.Cos(a), height, radius * Mathf.Sin(a));
    }

    private static void Band(DetailSurface s, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3 n)
        => s.Quad(a, b, c, d, color, color, color, color, n);

    private static void Head(DetailSurface s)
    {
        for (int i = 0; i < RivetFacets; i++)
        {
            var a = Rim(i, RivetFacets, 1, -0.04f);
            var b = Rim(i+1, RivetFacets, 1, -0.04f);
            var c = Rim(i+1, RivetFacets, 0.75f, 0.48f);
            var d = Rim(i, RivetFacets, 0.75f, 0.48f);
            Band(s, a,b,c,d, Iron, a+b);
            s.Triangle(d,c,Vector3.Up*0.63f,Iron,Iron,Iron.Lightened(0.08f),Vector3.Up);
        }
    }

    private static void ShellWall(DetailSurface s)
    {
        for (int i = 0; i < ShellPlates; i++)
        {
            Vector3 Base(int j) => Rim(j,ShellPlates,0.92f+0.08f*Mathf.Cos(j*4),-0.10f);
            Vector3 Lip(int j) => Rim(j,ShellPlates,0.47f,0.73f+0.13f*Mathf.Cos((j%ShellPlates)*3)) + Vector3.Right*0.12f;
            var a = Base(i); var b = Base((i+1)%ShellPlates);
            var d = Lip(i); var c = Lip(i+1);
            var ridge = a.Lerp(d,0.48f)*1.10f;
            var tone = Shell.Darkened(0.06f*(i%3));
            s.Triangle(a,b,ridge,tone,tone,tone,a+b);
            Band(s,b,c,d,ridge,tone.Lightened(0.06f),a+b);
            var inner = new Vector3(0.12f,0.24f,0);
            s.Triangle(d,c,inner,Shell,Shell,Throat,Vector3.Up);
        }
    }

    private static void Stone(DetailSurface s, Color color, float height, float skew)
    {
        for (int i = 0; i < SplinterFacets; i++)
        {
            Vector3 Foot(int j) => Rim(j,SplinterFacets,0.90f+0.1f*Mathf.Sin((j%SplinterFacets)*3+skew),-0.16f);
            Vector3 Crown(int j) => Rim(j,SplinterFacets,0.65f,height*(0.72f+0.2f*Mathf.Sin((j%SplinterFacets)*4+skew)),0.17f);
            var a = Foot(i); var b = Foot(i+1); var c = Crown(i+1); var d = Crown(i);
            var tint = color.Darkened(0.055f*(i%3));
            Band(s,a,b,c,d,tint,a+b);
            s.Triangle(d,c,new(skew*0.31f,height,0.12f),tint,tint,color,Vector3.Up);
        }
    }

    private static void Flake(DetailSurface s)
    {
        Vector3[] rim = { new(-0.68f,0,-0.57f),new(0.12f,0,-0.86f),new(0.73f,0.09f,-0.4f),
            new(0.45f,0.39f,0.71f),new(-0.18f,0.51f,1),new(-0.83f,0.16f,0.24f) };
        var hinge = new Vector3(-0.08f,0.055f,-0.18f);
        var thickness = Vector3.Down*0.064f;
        for (int i = 0; i < rim.Length; i++)
        {
            var a = rim[i]; var b = rim[(i+1)%rim.Length];
            s.Triangle(a,b,hinge,Ochre,Ochre,Ochre,Vector3.Up);
            s.Triangle(a+thickness,b+thickness,hinge+thickness,Oxide,Oxide,Oxide,Vector3.Down);
            Band(s,a,b,b+thickness,a+thickness,Oxide,(a+b)*0.5f-hinge);
        }
    }

    private static void Blade(DetailSurface s)
    {
        for (int i = 0; i < BladeFolds; i++)
        {
            float u = (float)i/BladeFolds, v = (float)(i+1)/BladeFolds;
            foreach (int side in new[]{-1,1})
            {
                var a = BladePoint(u,0); var b = BladePoint(u,side);
                var c = BladePoint(v,side); var d = BladePoint(v,0);
                var midrib = Alga.Lightened(0.13f);
                s.Quad(a,b,c,d,new(midrib,u),new(Alga,u),new(Alga,v),new(midrib,v),Vector3.Up);
            }
        }
    }

    private static Vector3 BladePoint(float t, int side)
    {
        float w = 0.02f+0.12f*Mathf.Sin(Mathf.Pi*t);
        float fold = w*(0.48f*Mathf.Sin(t*9+0.7f)*side + (side == 0 ? 0.26f : 0));
        return new(0.12f*Mathf.Sin(t*5)*t+w*side, 0.16f*Mathf.Sin(t*2)+fold, t);
    }
}
