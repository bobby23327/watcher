using Godot;
using Godot.NativeInterop;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

public partial class Ocean
{
    private const SeaSurfaceKind PhysicalSeaSurface = SeaSurfaceKind.ShortWaveDamp | SeaSurfaceKind.WhaleFootprint;
    private static readonly StringName SeaSurfaceMask = "sea_surface_mask", SeaSurfacePatches = "sea_surface_patches";
    private static readonly StringName SeaSurfaceNight = "sea_surface_night";
    private readonly Vector4[] _seaSurfacePatches = new Vector4[SeaSurfaceFrame.PayloadVectors];
    private SeaSurfaceFrame _seaSurfaceFrame;
    private SeaSurfaceKind _seaSurfaceMask;
    private ulong _seaSurfaceWaveRevision = 1;
    private float _seaSurfaceNight;

    internal IBioluminescenceController BioluminescenceController { get; set; }
    internal SeaSurfaceKind ActiveSeaSurfaceMask => _seaSurfaceMask;
    internal float ActiveSeaSurfaceNight => _seaSurfaceNight;

    internal void SetSeaSurfaceModulation(in SeaSurfaceFrame frame, float nightFactor)
    {
        RequireVoyage();
        if (!(nightFactor >= 0f && nightFactor <= 1f)) throw new ArgumentOutOfRangeException(nameof(nightFactor));
        if (_seaSurfaceFrame != frame) SetSeaSurfacePatches(frame);
        float night = (_seaSurfaceMask & SeaSurfaceKind.Bioluminescence) != 0 ? nightFactor : 0f;
        if (_seaSurfaceNight == night) return;
        _seaSurfaceNight = night;
        _water.SetShaderParameter(SeaSurfaceNight, night);
    }

    private void SetSeaSurfacePatches(in SeaSurfaceFrame frame)
    {
        frame.Validate();
        bool physicalChanged = _seaSurfaceFrame.FirstDamp != frame.FirstDamp
            || _seaSurfaceFrame.SecondDamp != frame.SecondDamp
            || _seaSurfaceFrame.Footprint != frame.Footprint;
        if (physicalChanged)
        {
            _shoreQueryVersion++;
            _seaSurfaceWaveRevision++;
        }
        _seaSurfaceFrame = frame;
        var mask = frame.Mask;
        if (mask != SeaSurfaceKind.None)
        {
            frame.Pack(_seaSurfacePatches);
            _water.SetShaderParameter(SeaSurfacePatches, _seaSurfacePatches);
        }
        if (_seaSurfaceMask == mask) return;
        _seaSurfaceMask = mask;
        _water.SetShaderParameter(SeaSurfaceMask, (int)mask);
    }

    private SeaSurfaceWaves SampleSeaSurfaceWaves(Vector2 coastXZ, float gridSpan) => (_seaSurfaceMask & PhysicalSeaSurface) != 0
        ? _seaSurfaceFrame.SampleWaves(HillChartPosition(coastXZ), gridSpan) : default;

    internal void BindSeaSurfaceWaves(OceanShaderParameters parameters, ref ulong revision)
    {
        if (revision == _seaSurfaceWaveRevision) return;
        int mask = (int)(_seaSurfaceMask & PhysicalSeaSurface);
        if (mask != 0) parameters.SetVectors(SeaSurfacePatches, _seaSurfacePatches);
        parameters.Set(SeaSurfaceMask, mask);
        revision = _seaSurfaceWaveRevision;
    }

    // Standalone shader fixtures can supply their own surface outside Ocean.
    internal static void SyncSeaSurfaceWaves(ShaderMaterial water, ShaderMaterial destination)
    {
        int mask = water.GetShaderParameter(SeaSurfaceMask).AsInt32() & (int)PhysicalSeaSurface;
        if (mask != 0)
        {
            using var patches = water.GetShaderParameter(SeaSurfacePatches);
            destination.SetShaderParameter(SeaSurfacePatches, patches);
        }
        if (mask != destination.GetShaderParameter(SeaSurfaceMask).AsInt32())
            destination.SetShaderParameter(SeaSurfaceMask, mask);
    }
}

// Water producers publish typed values here. Consumers track the revision of their last copy.
internal sealed class OceanShaderParameters
{
    private abstract class Entry
    {
        internal ulong Revision;
        internal abstract void Copy(OceanShaderParameters destination, StringName name);
    }

    private sealed class Entry<[MustBeVariant] T> : Entry
    {
        internal T Value;
        internal override void Copy(OceanShaderParameters destination, StringName name) => destination.Set(name, Value);
    }

    private static readonly ConditionalWeakTable<ShaderMaterial, OceanShaderParameters> Materials = new();
    private readonly ShaderMaterial _material;
    private readonly Dictionary<StringName, Entry> _values = [];
    private readonly Dictionary<StringName, int> _mirrorIndices = [];
    private readonly List<MirrorSlot> _mirrorSlots = [];
    private ulong _revision, _mirrorRevision;

    private sealed class MirrorSlot(StringName name)
    {
        internal readonly StringName Name = name;
        internal Variant Value;
        internal ulong Revision;
        internal bool Valid;
    }

    private OceanShaderParameters(ShaderMaterial material) => _material = material;

    internal static OceanShaderParameters For(ShaderMaterial material) =>
        Materials.GetValue(material, static key => new(key));

    internal bool Owns(ShaderMaterial material) => _material == material;

    internal MaterialMirror MirrorTo(ShaderMaterial destination) => new(this, destination);

    private int RegisterMirrorUniform(StringName name)
    {
        if (_mirrorIndices.TryGetValue(name, out int index)) return index;
        index = _mirrorSlots.Count;
        _mirrorSlots.Add(new(name));
        _mirrorIndices[name] = index;
        return index;
    }

    internal void PollMirrors()
    {
        // Read each shared uniform from ShaderMaterial once per render pass across all specialized tiers.
        for (int i = 0; i < _mirrorSlots.Count; i++)
        {
            var slot = _mirrorSlots[i];
            var current = _material.GetShaderParameter(slot.Name);
            if (slot.Valid && EqualParameter(current, slot.Value))
            {
                current.Dispose();
                continue;
            }
            slot.Value.Dispose();
            slot.Value = current;
            slot.Valid = true;
            slot.Revision = ++_mirrorRevision;
        }
    }

    internal void ClearMirrorCache()
    {
        for (int i = 0; i < _mirrorSlots.Count; i++)
        {
            _mirrorSlots[i].Value.Dispose();
            _mirrorSlots[i].Value = default;
            _mirrorSlots[i].Valid = false;
            _mirrorSlots[i].Revision = 0;
        }
    }

    private static bool EqualParameter(Variant current, Variant previous)
    {
        if (current.VariantType != previous.VariantType) return false;
        return current.VariantType switch
        {
            Variant.Type.Nil => true,
            Variant.Type.Bool => current.AsBool() == previous.AsBool(),
            Variant.Type.Int => current.AsInt64() == previous.AsInt64(),
            Variant.Type.Float => BitConverter.DoubleToInt64Bits(current.AsDouble()) == BitConverter.DoubleToInt64Bits(previous.AsDouble()),
            Variant.Type.Vector2 => current.AsVector2() == previous.AsVector2(),
            Variant.Type.Vector3 => current.AsVector3() == previous.AsVector3(),
            Variant.Type.Vector4 => current.AsVector4() == previous.AsVector4(),
            Variant.Type.Color => current.AsColor() == previous.AsColor(),
            Variant.Type.Vector2I => current.AsVector2I() == previous.AsVector2I(),
            Variant.Type.Vector3I => current.AsVector3I() == previous.AsVector3I(),
            Variant.Type.Vector4I => current.AsVector4I() == previous.AsVector4I(),
            Variant.Type.Object => ReferenceEquals(current.AsGodotObject(), previous.AsGodotObject()),
            _ => NativeVariantEquals(current, previous)
        };
    }

    private static bool NativeVariantEquals(Variant current, Variant previous)
    {
        using var a = current.CopyNativeVariant();
        using var b = previous.CopyNativeVariant();
        return NativeFuncs.godotsharp_variant_equals(a, b).ToBool();
    }

    internal sealed class MaterialMirror
    {
        private readonly OceanShaderParameters _owner;
        private readonly ShaderMaterial _destination;
        private readonly int[] _slots;
        private ulong _syncedRevision;
        private bool _synchronized;

        internal MaterialMirror(OceanShaderParameters owner, ShaderMaterial destination)
        {
            _owner = owner;
            _destination = destination;
            using var uniforms = destination.Shader.GetShaderUniformList();
            if (uniforms.Count == 0) throw new InvalidOperationException("The secondary ocean shader has no uniforms.");
            _slots = new int[uniforms.Count];
            for (int i = 0; i < uniforms.Count; i++)
            {
                using var entry = uniforms[i];
                using var fields = entry.AsGodotDictionary();
                using var name = fields["name"];
                _slots[i] = owner.RegisterMirrorUniform(name.AsStringName());
            }
        }

        internal void Sync()
        {
            if (_synchronized && _syncedRevision == _owner._mirrorRevision) return;
            var slots = _owner._mirrorSlots;
            for (int i = 0; i < _slots.Length; i++)
            {
                var slot = slots[_slots[i]];
                if (_synchronized && slot.Revision <= _syncedRevision) continue;
                _destination.SetShaderParameter(slot.Name, slot.Value);
            }
            _syncedRevision = _owner._mirrorRevision;
            _synchronized = true;
        }

        internal void Clear()
        {
            var slots = _owner._mirrorSlots;
            for (int i = 0; i < _slots.Length; i++)
            {
                var slot = slots[_slots[i]];
                // A detached material can otherwise keep FFT and reflection textures alive past their owners.
                if (slot.Valid && slot.Value.VariantType == Variant.Type.Object)
                    _destination.SetShaderParameter(slot.Name, default);
            }
            _syncedRevision = 0;
            _synchronized = false;
        }
    }

    internal void Set<[MustBeVariant] T>(StringName name, T value) => Store(name, value, write: true);

    internal void Remember<[MustBeVariant] T>(StringName name, T value) => Store(name, value, write: false);

    private void Store<[MustBeVariant] T>(StringName name, T value, bool write)
    {
        if (_values.TryGetValue(name, out var found) && found is Entry<T> previous)
        {
            if (EqualityComparer<T>.Default.Equals(previous.Value, value)) return;
        }
        else
        {
            previous = new();
            _values[name] = previous;
        }
        if (write)
        {
            using var parameter = Variant.From(value);
            _material.SetShaderParameter(name, parameter);
        }
        previous.Value = value;
        previous.Revision = ++_revision;
    }

    internal bool TryGet<[MustBeVariant] T>(StringName name, out T value)
    {
        if (_values.TryGetValue(name, out var found) && found is Entry<T> entry)
        {
            value = entry.Value;
            return true;
        }
        value = default;
        return false;
    }

    internal void SetVectors(StringName name, Vector4[] values)
    {
        if (TryGet<Vector4[]>(name, out var old) && old.AsSpan().SequenceEqual(values)) return;
        Set(name, (Vector4[])values.Clone());
    }

    internal void CopyTo(OceanShaderParameters destination, ReadOnlySpan<StringName> names, ref ulong revision)
    {
        if (revision == _revision) return;
        foreach (var name in names)
            if (_values.TryGetValue(name, out var value) && value.Revision > revision)
                value.Copy(destination, name);
        revision = _revision;
    }

    internal void Invalidate() => _values.Clear();

    internal void Capture(StringName name)
    {
        using var value = _material.GetShaderParameter(name);
        StoreVariant(name, value, write: false);
    }

    internal void SetVariant(StringName name, Variant value) => StoreVariant(name, value, write: true);

    private void StoreVariant(StringName name, Variant value, bool write)
    {
        switch (value.VariantType)
        {
            case Variant.Type.Nil: Store<GodotObject>(name, null, write); break;
            case Variant.Type.Object: Store(name, value.AsGodotObject(), write); break;
            case Variant.Type.Bool: Store(name, value.AsBool(), write); break;
            case Variant.Type.Int: Store(name, value.AsInt32(), write); break;
            case Variant.Type.Float: Store(name, value.AsSingle(), write); break;
            case Variant.Type.Vector2: Store(name, value.AsVector2(), write); break;
            case Variant.Type.Vector2I: Store(name, value.AsVector2I(), write); break;
            case Variant.Type.Vector3: Store(name, value.AsVector3(), write); break;
            case Variant.Type.Vector4: Store(name, value.AsVector4(), write); break;
            case Variant.Type.Color: Store(name, value.AsColor(), write); break;
            case Variant.Type.Transform3D: Store(name, value.AsTransform3D(), write); break;
            case Variant.Type.Projection: Store(name, value.AsProjection(), write); break;
            default: throw new ArgumentException($"Unsupported ocean uniform {name} ({value.VariantType}).", nameof(value));
        }
    }
}
