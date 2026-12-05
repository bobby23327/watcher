using Godot;
using System;

internal sealed class ModelPaintBinding : IDisposable
{
    private readonly ModelPaintPrograms _programs;
    private readonly Material _source;
    private readonly Action<ModelPaintBinding> _dirty;
    private ModelPaintPrograms.Program _program;
    private Shader _authorShader;
    private string _standardCode;
    private int _users, _skinUsers;
    private bool _disposed, _sourceDirty;
    internal bool InUse => _users > 0;
    internal int StandardIndex { get; set; } = -1;

    internal ModelPaintPrograms.Program Program => _program;

    internal ModelPaintBinding(Material source, ModelPaintPrograms programs, Action<ModelPaintBinding> dirty)
    {
        _source = source;
        _programs = programs;
        _dirty = dirty;
        source.Changed += MarkSourceDirty;
        source.PropertyListChanged += MarkSourceDirty;
    }

    private void MarkSourceDirty()
    {
        // Resource changes can replace the server-side shader even when the composed code is identical.
        _sourceDirty = true;
        _dirty(this);
    }

    internal void AddUse(bool skinUv)
    {
        _users++;
        if (skinUv) _skinUsers++;
        if (_users == 1 || (skinUv && _skinUsers == 1)) Refresh(forceBind: _users == 1);
    }

    internal int RemoveUse(bool skinUv)
    {
        if (_users == 0 || (skinUv && _skinUsers == 0))
            throw new InvalidOperationException("The paint material has no matching use to release.");
        _users--;
        if (skinUv && --_skinUsers == 0 && _users > 0) _dirty(this);
        return _users;
    }

    internal void PollStandard()
    {
        if (!GodotObject.IsInstanceValid(_source)) return;
        var code = ModelPaintStandard.Source((BaseMaterial3D)_source);
        if (!ReferenceEquals(code, _standardCode)) RefreshProgram(code, null, forceBind: true);
    }

    internal void Refresh() => Refresh(forceBind: false);

    private void Refresh(bool forceBind)
    {
        if (!GodotObject.IsInstanceValid(_source)) return;
        var shader = (_source as ShaderMaterial)?.Shader;
        if (shader != _authorShader)
        {
            if (GodotObject.IsInstanceValid(_authorShader)) _authorShader.Changed -= MarkSourceDirty;
            _authorShader = shader;
            if (shader != null) shader.Changed += MarkSourceDirty;
        }
        string code = _source is BaseMaterial3D standard ? ModelPaintStandard.Source(standard) : shader?.Code;
        RefreshProgram(code, shader, forceBind || (_source is BaseMaterial3D && !ReferenceEquals(code, _standardCode)));
    }

    private void RefreshProgram(string code, Shader shader, bool forceBind)
    {
        forceBind |= _sourceDirty;
        _sourceDirty = false;
        _standardCode = code;
        bool skinUv = _skinUsers != 0;
        if (!forceBind && _program?.Key == new ModelPaintPrograms.Key(code, shader, skinUv)) return;
        var program = _programs.Acquire(code, shader, skinUv);
        if (program?.Shader != null) RenderingServer.MaterialSetShader(_source.GetRid(), program.Shader.GetRid());
        else if (_program?.Shader != null) Restore();
        _programs.Release(_program);
        _program = program;
    }

    private void Restore()
    {
        if (_source is ShaderMaterial custom)
        {
            RenderingServer.MaterialSetShader(custom.GetRid(), custom.Shader?.GetRid() ?? default);
            return;
        }
        var standard = (BaseMaterial3D)_source;
        if (standard.StencilMode != BaseMaterial3D.StencilModeEnum.Disabled)
        {
            // Stencil materials use the native shader. GetRid flushes the new material key.
            standard.GetRid();
            return;
        }
        // Without stencil, Godot keys the comparison but emits identical shader code for both values.
        var comparison = standard.StencilCompare;
        standard.StencilCompare = comparison == BaseMaterial3D.StencilCompareEnum.Always
            ? BaseMaterial3D.StencilCompareEnum.Equal : BaseMaterial3D.StencilCompareEnum.Always;
        standard.GetRid();
        standard.StencilCompare = comparison;
        standard.GetRid();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // A scene may explicitly dispose its material before its mesh leaves the tree.
        if (GodotObject.IsInstanceValid(_source))
        {
            _source.Changed -= MarkSourceDirty;
            _source.PropertyListChanged -= MarkSourceDirty;
            if (_program?.Shader != null) Restore();
        }
        if (GodotObject.IsInstanceValid(_authorShader)) _authorShader.Changed -= MarkSourceDirty;
        _programs.Release(_program);
        _program = null;
    }
}
