using Godot;
using System;

internal sealed class LanternFlowDomain
{
    public const int Width = 24, Height = 16, Depth = 24;
    public const float CellMetres = 0.5f;
    public static readonly Vector3 Centre = new(0, 14.27f, 0);
    public static readonly Vector3 Size = new(Width * CellMetres, Height * CellMetres, Depth * CellMetres);
    public const int Row = Width + 2, Slice = Row * (Height + 2), Volume = Slice * (Depth + 2);
    private const int LanternBays = 12;
    private const float GlassRadius = 3.36f, DeckHeight = 12.01f, EaveHeight = 16.03f;
    private const float DoorHalfWidth = 0.80f, DoorLintel = 14.10f, FoundationRadius = 3.60f;
    private const float RoofRise = 1.24f, RoofThickness = 0.48f, GalleryRadius = 4.59f;
    private const float MachineryRadius = 0.78f, MachineryTop = 15.23f;
    private readonly bool[] _interior = new bool[Volume];
    private readonly bool[] _belowRoof = new bool[Volume];
    public readonly bool[] Solid = new bool[Volume];
    public readonly int[] Cells = new int[Width * Height * Depth];
    public readonly byte[] OpenFaceCount = new byte[Volume];
    public readonly bool[][] FaceOpen = { new bool[Volume], new bool[Volume], new bool[Volume] };
    public static readonly int[] Strides = { 1, Row, Slice };

    public LanternFlowDomain()
    {
        for (int z = 0; z <= Depth + 1; z++)
        for (int y = 0; y <= Height + 1; y++)
        for (int x = 0; x <= Width + 1; x++)
            ClassifyCell(x, y, z);
        for (int z = 0; z <= Depth; z++)
        for (int y = 0; y <= Height; y++)
        for (int x = 0; x <= Width; x++)
            BuildFaces(x, y, z);
        foreach (int i in Cells)
        for (int a = 0; a < Strides.Length; a++)
            OpenFaceCount[i] += (byte)((FaceOpen[a][i] ? 1 : 0) + (FaceOpen[a][i - Strides[a]] ? 1 : 0));
    }

    public static int Index(int x, int y, int z) => x + y * Row + z * Slice;
    public static int TextureIndex(int x, int y, int z) => x - 1 + Width * (y - 1 + Height * (z - 1));
    public static Vector3 Position(int x, int y, int z) =>
        Centre - 0.5f * Size + CellMetres * new Vector3(x - 0.5f, y - 0.5f, z - 0.5f);

    private void ClassifyCell(int x, int y, int z)
    {
        int cell = Index(x, y, z);
        Vector3 point = Position(x, y, z);
        float radius = MathF.Sqrt(point.X * point.X + point.Z * point.Z);
        float sector = MathF.IEEERemainder(MathF.Atan2(point.X, point.Z), Mathf.Tau / LanternBays);
        _interior[cell] = radius * MathF.Cos(sector) < GlassRadius * MathF.Cos(MathF.PI / LanternBays);
        float roof = EaveHeight + RoofRise * (1f - radius / GlassRadius);
        _belowRoof[cell] = point.Y < roof;
        Solid[cell] = (point.Y < DeckHeight && radius < FoundationRadius)
            || (MathF.Abs(point.Y - DeckHeight) < CellMetres / 2f && radius < GalleryRadius)
            || (radius < GlassRadius && point.Y >= roof && point.Y < roof + RoofThickness)
            || (radius < MachineryRadius && point.Y >= DeckHeight && point.Y < MachineryTop);
        if (x is >= 1 and <= Width && y is >= 1 and <= Height && z is >= 1 and <= Depth)
            Cells[TextureIndex(x, y, z)] = cell;
    }

    private void BuildFaces(int x, int y, int z)
    {
        int i = Index(x, y, z);
        Vector3 p = Position(x, y, z);
        SetFace(0, i, p + Vector3.Right * (CellMetres / 2f));
        SetFace(1, i, p + Vector3.Up * (CellMetres / 2f));
        SetFace(2, i, p + Vector3.Back * (CellMetres / 2f));
    }

    private void SetFace(int axis, int i, Vector3 p)
    {
        int next = i + Strides[axis];
        if (Solid[i] || Solid[next]) return;
        if (_interior[i] && _interior[next] && _belowRoof[i] != _belowRoof[next]) return;
        bool behindGlazing = _interior[i] != _interior[next] && p.Y >= DeckHeight && p.Y <= EaveHeight;
        bool doorway = MathF.Abs(p.X) < DoorHalfWidth && p.Z > 0f && p.Y < DoorLintel;
        FaceOpen[axis][i] = !behindGlazing || doorway;
    }

    public bool StartsWithSeaFog(int i) => !Solid[i] && (!_interior[i] || !_belowRoof[i]);

    public static float Sample(byte[] snapshot, Vector3 local)
    {
        Vector3 coord = (local - Centre + Size / 2f) / CellMetres;
        if (coord.X < 0 || coord.Y < 0 || coord.Z < 0 || coord.X >= Width || coord.Y >= Height || coord.Z >= Depth)
            return 0f;
        coord = (coord - Vector3.One * 0.5f).Clamp(Vector3.Zero, new Vector3(Width - 1, Height - 1, Depth - 1));
        Vector3I a = (Vector3I)coord.Floor();
        Vector3I b = (a + Vector3I.One).Min(new Vector3I(Width - 1, Height - 1, Depth - 1));
        Vector3 weight = coord - (Vector3)a;
        int near = Width * Height * a.Z, far = Width * Height * b.Z;
        float RowValue(int y, int slice) => Mathf.Lerp(snapshot[slice + Width * y + a.X], snapshot[slice + Width * y + b.X], weight.X);
        float LayerValue(int slice) => Mathf.Lerp(RowValue(a.Y, slice), RowValue(b.Y, slice), weight.Y);
        return Mathf.Lerp(LayerValue(near), LayerValue(far), weight.Z) / byte.MaxValue;
    }
}
