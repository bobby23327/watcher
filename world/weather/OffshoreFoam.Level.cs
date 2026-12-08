using Godot;

public partial class OffshoreFoam
{
    private readonly record struct HistoryField(Vector4 Domain, Texture2D Texture)
    {
        internal void Bind(OceanShaderParameters pass, StringName domain, StringName texture)
        {
            pass.Set(domain, Domain);
            pass.Set(texture, Texture);
        }
    }

    private sealed class HistoryTargets
    {
        private readonly SubViewport[] _fields = new SubViewport[2];
        private readonly ShaderMaterial[] _passes = new ShaderMaterial[2];
        private readonly Texture2D[] _textures = new Texture2D[2];
        private readonly ulong[] _controlRevisions = new ulong[2], _fieldRevisions = new ulong[2];
        private readonly ulong[] _waveRevisions = new ulong[2], _voyageRevisions = new ulong[2];
        private readonly Ocean _ocean;
        private int _latest;
        internal ShaderMaterial Material => _passes[_latest];
        internal SubViewport FirstViewport => _fields[0];

        internal HistoryTargets(OffshoreFoam owner, Shader shader, string name, int side = Side)
        {
            _ocean = owner._ocean;
            for (int i = 0; i < _fields.Length; i++)
            {
                var field = FoamTransport.CreateField(new(side, side), shader, out _passes[i]);
                owner._ocean.BindHillMaterial(_passes[i]);
                field.Name = name + i;
                owner.AddChild(field);
                _fields[i] = field;
                _textures[i] = field.GetTexture();
            }
        }

        internal void OrderPair()
        {
            SetRenderParent(_fields[0], _fields[1]);
            // Parent changes alone leave Godot's active viewport ordering cached.
            var last = _fields[1].GetViewportRid();
            RenderingServer.ViewportSetActive(last, false);
            RenderingServer.ViewportSetActive(last, true);
        }

        internal void DrawBefore(SubViewport receiver)
        {
            foreach (var field in _fields) SetRenderParent(field, receiver);
        }

        private static void SetRenderParent(SubViewport child, SubViewport parent) =>
            RenderingServer.ViewportSetParentViewport(child.GetViewportRid(), parent.GetViewportRid());

        internal OceanShaderParameters Begin()
        {
            // Drop last tick's read dependency before the same target becomes writable again.
            OceanShaderParameters.For(_passes[_latest]).Set<Texture2D>(Previous, null);
            _latest = 1 - _latest;
            var pass = OceanShaderParameters.For(_passes[_latest]);
            var surface = _ocean.WaterParameters;
            surface.CopyTo(pass, FoamTransport.SurfaceControls, ref _controlRevisions[_latest]);
            surface.CopyTo(pass, FoamTransport.SurfaceFields, ref _fieldRevisions[_latest]);
            surface.CopyTo(pass, VoyageInputs, ref _voyageRevisions[_latest]);
            _ocean.BindSeaSurfaceWaves(pass, ref _waveRevisions[_latest]);
            return pass;
        }

        internal Texture2D Publish()
        {
            _fields[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            return _textures[_latest];
        }

        internal void Clear()
        {
            _fields[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            OceanShaderParameters.For(_passes[_latest]).Set<Texture2D>(Previous, null);
        }
    }

    private sealed class WaveLevel(OffshoreFoam owner, Shader shader, string name, float cellMeters,
            StringName domainUniform, StringName historyUniform)
    {
        private static readonly StringName Domain = "offshore_foam_domain", OldDomain = "previous_domain";
        private static readonly StringName ParentDomain = "coarse_previous_domain", ParentHistory = "coarse_previous_foam";
        private static readonly StringName ContactOrbits = "track_contact_orbits";
        private static readonly StringName SeparateBands = "separate_band_history";
        private readonly HistoryTargets _targets = new(owner, shader, name);
        private readonly float _width = Side * cellMeters;
        internal HistoryField Current { get; private set; }
        internal void DrawBefore(SubViewport receiver) => _targets.DrawBefore(receiver);
        internal Vector2 CenterAt(Vector2 eye) => (eye / cellMeters).Round() * cellMeters;

        internal bool IsDisjoint(Vector2 center)
        {
            var offset = (center - new Vector2(Current.Domain.X, Current.Domain.Y)).Abs();
            return Current.Domain.W > 0f && Mathf.Max(offset.X, offset.Y) >= _width;
        }

        internal void Advance(ShaderMaterial water, Vector2 center, float seconds, HistoryField coarseBefore, bool contactOrbits)
        {
            var domain = new Vector4(center.X, center.Y, 1f / _width, 1f);
            var pass = _targets.Begin();
            Current.Bind(pass, OldDomain, Previous);
            coarseBefore.Bind(pass, ParentDomain, ParentHistory);
            pass.Set(Domain, domain);
            pass.Set(Step, seconds);
            pass.Set(ContactOrbits, contactOrbits);
            pass.Set(SeparateBands, cellMeters == NearCellMeters);
            Current = new(domain, _targets.Publish());
            Current.Bind(OceanShaderParameters.For(water), domainUniform, historyUniform);
        }

        internal void Clear(ShaderMaterial water)
        {
            if (Current.Domain.W == 0f) return;
            _targets.Clear();
            Current = default;
            Current.Bind(OceanShaderParameters.For(water), domainUniform, historyUniform);
        }
    }
}
