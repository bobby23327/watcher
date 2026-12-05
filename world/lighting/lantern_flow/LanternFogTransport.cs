using Godot;
using System;
using System.Threading.Tasks;

internal sealed class LanternFogTransport
{
    public const float StepSeconds = 1f / 20f;
    private const int FluxSubsteps = 2;
    public const float FluxSeconds = StepSeconds / FluxSubsteps;
    internal const int CellCount = LanternFlowDomain.Width * LanternFlowDomain.Height * LanternFlowDomain.Depth;
    private const float DissipationPerSecond = 0.055f;
    private readonly LanternFlowDomain _domain = new();
    private readonly LanternAirflow _air;
    private float[] _density = new float[LanternFlowDomain.Volume];
    private float[] _next = new float[LanternFlowDomain.Volume];
    private float _time;

    public LanternFogTransport()
    {
        _air = new LanternAirflow(_domain);
        for (int z = 1; z <= LanternFlowDomain.Depth; z++)
        for (int y = 1; y <= LanternFlowDomain.Height; y++)
        for (int x = 1; x <= LanternFlowDomain.Width; x++)
        {
            int i = LanternFlowDomain.Index(x, y, z);
            var p = LanternFlowDomain.Position(x, y, z);
            if (_domain.StartsWithSeaFog(i))
                _density[i] = Inlet(p, _time);
        }
    }

    public void Advance(Vector2 ventilation, byte[] output) => Advance(ventilation, 1, output);

    private void Advance(Vector2 ventilation, int steps, Span<byte> output)
    {
        if (output.Length != _domain.Cells.Length)
            throw new ArgumentException("Density snapshot must match the lantern grid.", nameof(output));
        for (int i = 0; i < steps; i++) Step(ventilation);
        for (int n = 0; n < output.Length; n++)
            output[n] = (byte)Math.Clamp((int)(_density[_domain.Cells[n]] * byte.MaxValue + 0.5f), 0, byte.MaxValue);
    }

    private void Step(Vector2 ventilation)
    {
        _time += StepSeconds;
        _air.SetVentilation(_time, ventilation);
        FillBoundary();
        for (int i = 0; i < FluxSubsteps; i++) Transport();
    }

    // The worker can finish a detached chamber's simulation without holding its scene or render resources.
    internal sealed class Batch
    {
        private LanternFogTransport _transport;
        private byte[] _staging = new byte[CellCount];
        private Task _work;
        private bool _discard;

        internal bool IsPending => _work != null;

        internal void Queue(Vector2 ventilation, int steps)
        {
            if (_work != null) throw new InvalidOperationException("A lantern fog batch is already running.");
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
            _discard = false;
            _work = Task.Run(() =>
            {
                _transport ??= new LanternFogTransport();
                _transport.Advance(ventilation, steps, _staging);
            });
        }

        internal void DiscardPendingPublication() => _discard = true;

        internal bool TryPublish(bool visible, ref byte[] published)
        {
            if (_work is not { IsCompleted: true }) return false;
            var completed = _work;
            _work = null;
            completed.GetAwaiter().GetResult();
            if (!visible || _discard) return false;
            (published, _staging) = (_staging, published);
            return true;
        }
    }

    private static float Inlet(Vector3 p, float seconds)
    {
        float height = p.Y - LanternFlowDomain.Centre.Y;
        float sheet = MathF.Sin(1.3f * p.X + 0.48f * p.Z + 0.63f * height - 0.83f * seconds);
        float fold = MathF.Sin(0.89f * p.Z - 1.09f * height + 0.45f * seconds + 1.38f * sheet);
        return Math.Clamp(0.45f + 0.32f * sheet + 0.24f * fold, 0f, 1f);
    }

    private void FillBoundary()
    {
        const int nx = LanternFlowDomain.Width, ny = LanternFlowDomain.Height, nz = LanternFlowDomain.Depth;
        for (int z = 1; z <= nz; z++)
        for (int y = 1; y <= ny; y++)
        {
            SetInlet(0, y, z); SetInlet(nx + 1, y, z);
        }
        for (int z = 1; z <= nz; z++)
        for (int x = 1; x <= nx; x++)
        {
            SetInlet(x, 0, z); SetInlet(x, ny + 1, z);
        }
        for (int y = 1; y <= ny; y++)
        for (int x = 1; x <= nx; x++)
        {
            SetInlet(x, y, 0); SetInlet(x, y, nz + 1);
        }
    }

    private void SetInlet(int x, int y, int z)
    {
        int i = LanternFlowDomain.Index(x, y, z);
        _density[i] = _next[i] = Inlet(LanternFlowDomain.Position(x, y, z), _time);
    }

    private void Transport()
    {
        var u = _air.Velocity[0]; var v = _air.Velocity[1]; var w = _air.Velocity[2];
        const int y = LanternFlowDomain.Row, z = LanternFlowDomain.Slice;
        const float dtOverDx = FluxSeconds / LanternFlowDomain.CellMetres;
        float decay = MathF.Exp(-FluxSeconds * DissipationPerSecond);
        foreach (int i in _domain.Cells)
        {
            float centre = _density[i];
            float delta = MathF.Max(0, u[i - 1]) * (_density[i - 1] - centre) + MathF.Min(0, u[i]) * (centre - _density[i + 1])
                + MathF.Max(0, v[i - y]) * (_density[i - y] - centre) + MathF.Min(0, v[i]) * (centre - _density[i + y])
                + MathF.Max(0, w[i - z]) * (_density[i - z] - centre) + MathF.Min(0, w[i]) * (centre - _density[i + z]);
            _next[i] = Math.Clamp((centre + delta * dtOverDx) * decay, 0f, 1f);
        }
        (_density, _next) = (_next, _density);
    }
}
