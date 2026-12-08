using Godot;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class WaterContactAtlas
{
    internal const int TileSide = 64;
    private const int TilePadding = 2;
    private readonly HeightDraw _top, _bottom;
    private Image _domains;
    private Color[] _domainValues = [];
    private readonly List<WaterContactCapture.ContactBody> _drawn = [];
    internal int Columns { get; private set; }
    internal SubViewport Upper { get; }
    internal SubViewport Lower { get; }
    internal ImageTexture BodyDomains { get; private set; }

    internal WaterContactAtlas(Node owner)
    {
        var material = new ShaderMaterial { Shader = LoadHeightShader() };
        Upper = MakeView("UpperContact");
        Lower = MakeView("LowerContact");
        owner.AddChild(Upper);
        owner.AddChild(Lower);
        _top = new(Upper, material, mirrorVertically: false);
        _bottom = new(Lower, material, mirrorVertically: true);
    }

    internal static (SubViewport View, Shader Shader) CreateWarmupView(Vector2I size)
    {
        var shader = LoadHeightShader();
        var view = MakeView("WaterContactHeight");
        view.Size = size;
        // The atlas uses a triangle array with heights in UV, which has a different Canvas key from a rectangle.
        var draw = new HeightDraw(view, new ShaderMaterial { Shader = shader }, mirrorVertically: false);
        draw.Add(Vector2.Zero, Vector3.Zero);
        draw.Add(Vector2.Zero, new Vector3((float)size.X / TileSide, 0f, 0f));
        draw.Add(Vector2.Zero, new Vector3(0f, 0f, (float)size.Y / TileSide));
        draw.QueueRedraw();
        return (view, shader);
    }

    private static Shader LoadHeightShader() => GD.Load<Shader>("res://world/weather/water_contact_height.gdshader")
        ?? throw new InvalidOperationException("The water contact height shader is missing.");

    private static SubViewport MakeView(string name) => new() {
        Name = name, Disable3D = true, UseHdr2D = true, TransparentBg = true,
        GuiDisableInput = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
    };

    internal void Draw(List<WaterContactCapture.ContactBody> bodies)
    {
        // Faces are immutable for a mesh revision. Identity and local pose also preserve atlas order.
        if (CollectionsMarshal.AsSpan(bodies).SequenceEqual(CollectionsMarshal.AsSpan(_drawn))) return;
        _drawn.Clear();
        _drawn.AddRange(bodies);
        if (bodies.Count == 0)
        {
            _top.Release();
            _bottom.Release();
            Upper.RenderTargetUpdateMode = Lower.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            return;
        }
        int columns = Mathf.CeilToInt(Mathf.Sqrt(bodies.Count));
        if (columns != Columns) Resize(columns);
        _top.Reset();
        _bottom.Reset();
        bool changedDomains = false;
        for (int i = 0; i < bodies.Count; i++) changedDomains |= ProjectBody(bodies[i], i);
        _top.QueueRedraw();
        _bottom.QueueRedraw();
        if (BodyDomains == null) BodyDomains = ImageTexture.CreateFromImage(_domains);
        else if (changedDomains) BodyDomains.Update(_domains);
        Upper.RenderTargetUpdateMode = Lower.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void Resize(int columns)
    {
        Columns = columns;
        Upper.Size = Lower.Size = Vector2I.One * (TileSide * columns);
        _domains?.Dispose();
        _domains = Image.CreateEmpty(columns, columns, false, Image.Format.Rgbaf);
        _domainValues = new Color[columns * columns];
        BodyDomains = null;
    }

    private bool ProjectBody(WaterContactCapture.ContactBody body, int index)
    {
        var center = body.Bounds.GetCenter();
        var size = body.Bounds.Size;
        float width = Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) * TileSide / (TileSide - 2 * TilePadding);
        int column = index % Columns, row = index / Columns;
        var domain = new Color(center.X, center.Y, center.Z, width);
        bool changed = _domainValues[index] != domain;
        if (changed)
        {
            _domainValues[index] = domain;
            _domains.SetPixel(column, row, domain);
        }
        var tile = new Vector2(column + 0.5f, row + 0.5f) * TileSide;
        var normalized = new Transform3D(body.Pose.Basis.Scaled(Vector3.One / width), (body.Pose.Origin - center) / width);
        float determinant = body.Pose.Basis.Determinant();
        if (!float.IsFinite(determinant) || determinant == 0f)
            throw new InvalidOperationException("A water contact solid needs an invertible transform.");
        bool positiveWinding = body.Surface.PositiveWinding == (determinant > 0f);
        var faces = body.Surface.Faces;
        for (int i = 0; i < faces.Length; i += 3)
            ProjectFace(tile, normalized * faces[i], normalized * faces[i + 1], normalized * faces[i + 2], positiveWinding);
        return changed;
    }

    private void ProjectFace(Vector2 tile, Vector3 a, Vector3 b, Vector3 c, bool positiveWinding)
    {
        float area = (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
        if (area == 0f) return;
        // A single occupied interval per vertical ray makes the outward-facing top and bottom projections disjoint on each map.
        var draw = (area > 0f) != positiveWinding ? _top : _bottom;
        draw.Add(tile, a);
        draw.Add(tile, b);
        draw.Add(tile, c);
    }

    private sealed class HeightDraw
    {
        private const int InitialVertices = 256;
        private const int LargestPooledProjection = 16384;
        private const int RetainedProjections = 4;
        private static readonly ArrayPool<Vector2> Vectors = ArrayPool<Vector2>.Create(LargestPooledProjection, RetainedProjections);
        private static readonly ArrayPool<int> Indices = ArrayPool<int>.Create(LargestPooledProjection, RetainedProjections);
        private readonly SubViewport _view;
        private readonly bool _mirrorVertically;
        private readonly Node2D _canvas;
        private Vector2[] _pixels = [], _heights = [];
        private int[] _indices = [];
        private int _count, _capacity;

        internal HeightDraw(SubViewport view, ShaderMaterial material, bool mirrorVertically)
        {
            _view = view;
            _mirrorVertically = mirrorVertically;
            _canvas = new Node2D { Material = material };
            _canvas.Draw += Submit;
            view.AddChild(_canvas);
            view.TreeExiting += Release;
        }

        internal void Reset() => _count = 0;

        internal void QueueRedraw() => _canvas.QueueRedraw();

        internal void Add(Vector2 tile, Vector3 vertex)
        {
            var pixel = tile + new Vector2(vertex.X, vertex.Z) * TileSide;
            if (_mirrorVertically) pixel.Y = _view.Size.Y - pixel.Y;
            if (_count == _capacity) Grow();
            _pixels[_count] = pixel;
            _heights[_count++] = new(0.5f + vertex.Y, 0f);
        }

        private void Grow()
        {
            int capacity = Math.Max(InitialVertices, checked(_capacity * 2));
            var pixels = Vectors.Rent(capacity);
            var heights = Vectors.Rent(capacity);
            var indices = Indices.Rent(capacity);
            _pixels.AsSpan(0, _count).CopyTo(pixels);
            _heights.AsSpan(0, _count).CopyTo(heights);
            for (int i = 0; i < capacity; i++) indices[i] = i;
            ReturnStorage();
            (_pixels, _heights, _indices, _capacity) = (pixels, heights, indices, capacity);
        }

        internal void Release()
        {
            ReturnStorage();
            (_pixels, _heights, _indices, _capacity, _count) = ([], [], [], 0, 0);
        }

        private void ReturnStorage()
        {
            if (_capacity == 0) return;
            Vectors.Return(_pixels);
            Vectors.Return(_heights);
            Indices.Return(_indices);
        }

        private void Submit()
        {
            if (_count == 0) return;
            RenderingServer.CanvasItemAddTriangleArray(_canvas.GetCanvasItem(), _indices.AsSpan(0, _count), _pixels.AsSpan(0, _count),
                ReadOnlySpan<Color>.Empty, _heights.AsSpan(0, _count), ReadOnlySpan<int>.Empty, ReadOnlySpan<float>.Empty,
                default, _count / 3);
        }
    }
}
