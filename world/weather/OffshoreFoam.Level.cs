using Godot;

public partial class OffshoreFoam
{
    private readonly record struct HistoryField(Vector4 Domain, Texture2D Texture)
    {
        internal void Bind(ShaderMaterial pass, StringName domain, StringName texture)
        {
            pass.SetShaderParameter(domain, Domain);
            pass.SetShaderParameter(texture, Texture);
        }
    }

    private sealed class HistoryTargets
    {
        private readonly SubViewport[] _fields = new SubViewport[2];
        private readonly ShaderMaterial[] _passes = new ShaderMaterial[2];
        private int _latest;
        internal SubViewport Destination => _fields[_latest];

        internal HistoryTargets(OffshoreFoam owner, Shader shader, string name, int side = Side)
        {
            for (int i = 0; i < _fields.Length; i++)
            {
                var field = FoamTransport.CreateField(new(side, side), shader, out _passes[i]);
                owner._ocean.BindHillMaterial(_passes[i]);
                field.Name = name + i;
                owner.AddChild(field);
                _fields[i] = field;
            }
        }

        internal ShaderMaterial Begin()
        {
            // Drop last tick's read dependency before the same target becomes writable again.
            _passes[_latest].SetShaderParameter(Previous, default(Variant));
            _latest = 1 - _latest;
            return _passes[_latest];
        }

        internal Texture2D Publish()
        {
            _fields[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            return _fields[_latest].GetTexture();
        }

        internal void Clear()
        {
            _fields[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            _passes[_latest].SetShaderParameter(Previous, default(Variant));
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
            pass.SetShaderParameter(Domain, domain);
            pass.SetShaderParameter(Step, seconds);
            pass.SetShaderParameter(ContactOrbits, contactOrbits);
            pass.SetShaderParameter(SeparateBands, cellMeters == NearCellMeters);
            BindWater(water, pass);
            Current = new(domain, _targets.Publish());
            Current.Bind(water, domainUniform, historyUniform);
        }

        internal void Clear(ShaderMaterial water)
        {
            if (Current.Domain.W == 0f) return;
            _targets.Clear();
            Current = default;
            Current.Bind(water, domainUniform, historyUniform);
        }
    }
}
