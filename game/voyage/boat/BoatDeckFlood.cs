using Godot;
using System;
using System.Collections.Generic;

internal sealed class BoatDeckFlood : IDisposable
{
    private const int Columns = 15, Rows = 33, Channels = 3;
    private const double TickSeconds = 1d / 30d;
    private const int MaximumTicksPerFrame = 4;
    internal const float EntryClearanceMeters = 0.008f;
    private const float StrongOvertoppingMeters = 0.55f;
    private const float ConnectionThreshold = 0.5f;
    private const float HeadLossPerCell = 0.036f;
    private const float LocalHeadLossPerTick = 0.10f;
    private const float MaximumFilmMeters = 0.022f;
    private const float DeckDrainMetersPerSecond = 0.014f;
    private const float WetMarkSeconds = 13f;
    private const float FullDownhillGrade = 0.20f;
    private const float MaximumFlowPerEdge = 0.20f;
    private const float DryEyeClearance = 0.08f;
    private const float FloorContactInset = 0.035f;
    private const float OutsideEyeMargin = 0.16f;

    private readonly record struct Entry(Vector3 Rim, int Cell);
    private readonly LaunchDeckProfile _deck;
    private readonly Vector3[] _floor = new Vector3[Columns * Rows];
    private readonly bool[] _onDeck = new bool[Columns * Rows];
    private readonly Vector4I[] _neighbors = new Vector4I[Columns * Rows];
    private readonly float[] _source = new float[Columns * Rows];
    private readonly float[] _runoff = new float[Columns * Rows];
    private readonly float[] _floorElevation = new float[Columns * Rows];
    private readonly byte[] _pixels = new byte[Columns * Rows * Channels];
    private readonly Entry[] _entries;
    private readonly Vector3[] _worldRim;
    private readonly float[] _rimDepth;
    private Vector3[] _cells = new Vector3[Columns * Rows];
    private Vector3[] _next = new Vector3[Columns * Rows];
    private Image _image;
    private ImageTexture _texture;
    private Transform3D _fromWorld = Transform3D.Identity;
    private double _elapsed = TickSeconds;
    private bool _wet;

    internal Vector4 Domain { get; }
    internal Vector2 Downhill { get; private set; }
    internal Texture2D Texture => _texture ??= ImageTexture.CreateFromImage(FieldImage());

    internal BoatDeckFlood(LaunchDeckProfile deck)
    {
        _deck = deck ?? throw new ArgumentNullException(nameof(deck));
        if (!(deck.HalfBeam > 0f && deck.Stern > deck.Bow)) throw new ArgumentException("The flood domain must have area.", nameof(deck));
        Domain = new(-deck.HalfBeam, deck.Bow, 0.5f / deck.HalfBeam, 1f / (deck.Stern - deck.Bow));
        _entries = PrepareDeck();
        _worldRim = new Vector3[_entries.Length];
        _rimDepth = new float[_entries.Length];
    }

    private Entry[] PrepareDeck()
    {
        var entries = new List<Entry>();
        float cellWidth = 1f / (Domain.Z * (Columns - 1));
        for (int row = 0; row < Rows; row++)
        {
            float z = Mathf.Lerp(_deck.Bow, _deck.Stern, (float)row / (Rows - 1));
            Vector3 rim = _deck.RimAt(z);
            float floor = _deck.FloorAt(z).Y;
            int port = Mathf.Clamp(Mathf.CeilToInt((_deck.HalfBeam - rim.X) / cellWidth - 0.5f), 0, Columns / 2);
            int starboard = Columns - 1 - port;
            for (int col = port; col <= starboard; col++)
            {
                float x = col * cellWidth - _deck.HalfBeam;
                int cell = row * Columns + col;
                _floor[cell] = new(x, floor, z);
                _onDeck[cell] = true;
                if (row == 0 || row == Rows - 1)
                    entries.Add(new(new(Mathf.Clamp(x, -rim.X, rim.X), rim.Y, z), cell));
            }
            entries.Add(new(rim with { X = -rim.X }, row * Columns + port));
            entries.Add(new(rim, row * Columns + starboard));
        }
        BuildNeighbors();
        // Consecutive rim points share displaced sea triangles when the batch follows the perimeter.
        entries.Sort(static (left, right) => RimOrder(left.Cell).CompareTo(RimOrder(right.Cell)));
        return entries.ToArray();
    }

    private static int RimOrder(int cell)
    {
        int row = cell / Columns, col = cell % Columns;
        if (row == 0) return col;
        if (row == Rows - 1) return Columns + Rows + (Columns - 1 - col);
        return col >= Columns / 2 ? Columns + row : 2 * Columns + 2 * Rows - row;
    }

    private void BuildNeighbors()
    {
        for (int i = 0; i < _neighbors.Length; i++)
        {
            int left = i % Columns > 0 ? ValidCell(i - 1) : -1;
            int right = i % Columns < Columns - 1 ? ValidCell(i + 1) : -1;
            _neighbors[i] = new(left, right, ValidCell(i - Columns), ValidCell(i + Columns));
        }
    }

    private int ValidCell(int index) => index >= 0 && index < _onDeck.Length && _onDeck[index] ? index : -1;

    internal void Advance(float seconds, Transform3D pose, bool nearby, RenderedWaterDepthSampler sample)
    {
        if (!float.IsFinite(seconds) || seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!pose.IsFinite()) throw new ArgumentException("Overtopping requires a finite hull pose.", nameof(pose));
        ArgumentNullException.ThrowIfNull(sample);
        _fromWorld = pose.AffineInverse();
        Downhill = new(-pose.Basis.X.Y, -pose.Basis.Z.Y);
        if (!nearby) { Reset(); return; }
        if (seconds == 0f) return;
        _elapsed += seconds;
        if (_elapsed < TickSeconds) return;
        bool incoming = SampleEntries(pose, sample);
        if (!incoming && !_wet)
        {
            _elapsed %= TickSeconds;
            return;
        }
        for (int tick = 0; tick < MaximumTicksPerFrame && _elapsed >= TickSeconds; tick++)
        {
            Step(pose.Basis);
            _elapsed -= TickSeconds;
        }
        Publish();
    }

    private bool SampleEntries(Transform3D pose, RenderedWaterDepthSampler sample)
    {
        for (int i = 0; i < _entries.Length; i++) _worldRim[i] = pose * _entries[i].Rim;
        sample(_worldRim, _rimDepth);
        Array.Clear(_source);
        bool incoming = false;
        for (int i = 0; i < _entries.Length; i++)
        {
            float head = _rimDepth[i];
            if (!float.IsFinite(head)) throw new InvalidOperationException("The launch rim needs finite wave depths.");
            if (head <= EntryClearanceMeters) continue;
            float force = Mathf.SmoothStep(EntryClearanceMeters, StrongOvertoppingMeters, head);
            float access = Mathf.Lerp(ConnectionThreshold + HeadLossPerCell, 1f, force);
            int cell = _entries[i].Cell;
            _source[cell] = Mathf.Max(_source[cell], access);
            incoming = true;
        }
        return incoming;
    }

    private void Step(Basis hull)
    {
        const float StepSeconds = (float)TickSeconds;
        RouteRunoff(hull);
        _wet = false;
        for (int i = 0; i < _cells.Length; i++)
        {
            if (!_onDeck[i]) continue;
            float access = AdvanceFront(i);
            float fresh = MaximumFilmMeters * Mathf.SmoothStep(ConnectionThreshold, 1f, access);
            float film = Mathf.Clamp(Mathf.Max(fresh, _runoff[i] - DeckDrainMetersPerSecond * StepSeconds), 0f, MaximumFilmMeters);
            float wetMark = Mathf.Max(_cells[i].Z - StepSeconds / WetMarkSeconds, Mathf.SmoothStep(0f, 0.008f, film));
            _next[i] = new(access, film, wetMark);
            _wet |= access > 0f || film > 0f || wetMark > 0f;
        }
        (_cells, _next) = (_next, _cells);
    }

    private float AdvanceFront(int cell)
    {
        // Each solve can reach one adjacent cell. Drawing the crest cannot admit water ahead of its arrival.
        float access = Mathf.Max(_source[cell], _cells[cell].X - LocalHeadLossPerTick);
        var neighbors = _neighbors[cell];
        for (int i = 0; i < 4; i++)
        {
            int from = neighbors[i];
            if (from >= 0) access = Mathf.Max(access, _cells[from].X - HeadLossPerCell);
        }
        return access;
    }

    private void RouteRunoff(Basis hull)
    {
        for (int i = 0; i < _cells.Length; i++)
        {
            _runoff[i] = _cells[i].Y;
            _floorElevation[i] = (hull * _floor[i]).Y;
        }
        for (int i = 0; i < _cells.Length; i++)
        {
            if (!_onDeck[i]) continue;
            var neighbors = _neighbors[i];
            if (neighbors.Y >= 0) RouteEdge(i, neighbors.Y);
            if (neighbors.W >= 0) RouteEdge(i, neighbors.W);
        }
    }

    private void RouteEdge(int a, int b)
    {
        float fall = _floorElevation[a] - _floorElevation[b];
        int from = fall >= 0f ? a : b, to = fall >= 0f ? b : a;
        float fraction = Mathf.Min(Mathf.Abs(fall) / (_floor[a].DistanceTo(_floor[b]) * FullDownhillGrade), 1f);
        float transfer = _cells[from].Y * fraction * MaximumFlowPerEdge;
        _runoff[from] -= transfer;
        _runoff[to] += transfer;
    }

    internal bool TryResolveDepth(Vector3 point, Func<Vector2, float> seaHeight, out float depth)
    {
        depth = 0f;
        var eye = _fromWorld * point;
        if (eye.Z < _deck.Bow || eye.Z > _deck.Stern || Mathf.Abs(eye.X) > _deck.HalfBeam + OutsideEyeMargin) return false;
        var floor = _deck.FloorAt(eye.Z);
        if (eye.Y < floor.Y - FloorContactInset || Mathf.Abs(eye.X) > _deck.RimAt(eye.Z).X + OutsideEyeMargin) return false;
        depth = seaHeight(new(point.X, point.Z)) - point.Y;
        if (Mathf.Abs(eye.X) > _deck.RimAt(eye.Z).X) return true;
        var crest = _fromWorld * (point + Vector3.Up * depth);
        if (crest.Z < _deck.Bow || crest.Z > _deck.Stern || Mathf.Abs(crest.X) > _deck.RimAt(crest.Z).X) return true;
        if (crest.Y < _deck.FloorAt(crest.Z).Y || SampleAccess(new(crest.X, crest.Z)) < ConnectionThreshold)
            depth = Mathf.Min(depth, -DryEyeClearance);
        return true;
    }

    internal float FilmAt(Vector2 point) => SampleChannel(point, 1) * MaximumFilmMeters;
    internal float SampleAccess(Vector2 point) => SampleChannel(point, 0);

    private float SampleChannel(Vector2 point, int channel)
    {
        Vector2 uv = ((point - new Vector2(Domain.X, Domain.Y)) * new Vector2(Domain.Z, Domain.W)).Clamp(Vector2.Zero, Vector2.One);
        Vector2 cell = uv * new Vector2(Columns - 1, Rows - 1);
        var low = (Vector2I)cell.Floor();
        int right = Mathf.Min(low.X + 1, Columns - 1), aft = Mathf.Min(low.Y + 1, Rows - 1);
        float left = Mathf.Lerp(Channel(low.X, low.Y, channel), Channel(low.X, aft, channel), cell.Y - low.Y);
        float far = Mathf.Lerp(Channel(right, low.Y, channel), Channel(right, aft, channel), cell.Y - low.Y);
        return Mathf.Lerp(left, far, cell.X - low.X);
    }

    private float Channel(int col, int row, int channel) => _pixels[(row * Columns + col) * Channels + channel] / 255f;

    private void Publish()
    {
        bool changed = false;
        for (int i = 0; i < _cells.Length; i++)
        {
            int offset = i * Channels;
            byte access = Quantize(_cells[i].X);
            byte film = Quantize(_cells[i].Y / MaximumFilmMeters);
            byte wetMark = Quantize(_cells[i].Z);
            changed |= _pixels[offset] != access || _pixels[offset + 1] != film || _pixels[offset + 2] != wetMark;
            _pixels[offset] = access;
            _pixels[offset + 1] = film;
            _pixels[offset + 2] = wetMark;
        }
        if (changed && _texture != null) _texture.Update(FieldImage());
    }

    private Image FieldImage()
    {
        _image ??= Image.CreateEmpty(Columns, Rows, false, Image.Format.Rgb8);
        _image.SetData(Columns, Rows, false, Image.Format.Rgb8, _pixels);
        return _image;
    }

    private static byte Quantize(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp(value, 0f, 1f) * 255f);

    internal void Reset()
    {
        _elapsed = TickSeconds;
        if (!_wet) return;
        Array.Clear(_cells);
        Array.Clear(_next);
        _wet = false;
        Publish();
    }

    public void Dispose()
    {
        _texture?.Dispose();
        _image?.Dispose();
    }
}
