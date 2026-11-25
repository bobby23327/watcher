using Godot;
using System;
using System.Collections.Generic;

internal sealed class ShoreSprayViewLayers : IDisposable
{
    // Bits above the twenty public layers keep the shared-world capture out of ordinary cameras.
    internal const uint Capture = 1u << 21;
    private const uint NativeAuxiliary = 1u << 23;
    private const uint PrivateLayers = Capture | NativeAuxiliary;
    private readonly Surf _owner;
    private readonly SceneTree _tree;
    private readonly HashSet<Camera3D> _cameras = new();
    private readonly HashSet<Light3D> _lights = new();
    private readonly Dictionary<Light3D, (uint Render, uint Illuminate)> _borrowedLights = new();
    private readonly Dictionary<Camera3D, uint> _borrowedCameras = new();

    internal ShoreSprayViewLayers(Surf owner)
    {
        _owner = owner;
        _tree = owner.GetTree();
        foreach (var camera in _tree.Root.FindChildren("*", "Camera3D", true, false)) Register(camera);
        foreach (var light in _tree.Root.FindChildren("*", "Light3D", true, false)) Register(light);
        _tree.NodeAdded += Register;
        _tree.NodeRemoved += Unregister;
    }

    internal void Apply(Camera3D eye, Camera3D capture)
    {
        var world = eye.GetWorld3D();
        foreach (var camera in _cameras)
        {
            if (camera == capture) continue;
            if (camera.GetWorld3D() != world)
            {
                ClearCamera(camera);
                continue;
            }
            bool native = camera != eye && (camera.CullMask & _owner.Layers) != 0;
            uint mask = native ? camera.CullMask | NativeAuxiliary : camera.CullMask & ~NativeAuxiliary;
            if (mask == camera.CullMask) continue;
            _borrowedCameras.TryAdd(camera, camera.CullMask & NativeAuxiliary);
            camera.CullMask = mask;
        }
        foreach (var light in _lights) SetLightLayers(light, eye, world);
        // Keep the authored mask available to submersion and other visibility decisions.
        RenderingServer.InstanceSetLayerMask(_owner.GetInstance(), NativeAuxiliary);
    }

    private void SetLightLayers(Light3D light, Camera3D eye, World3D world)
    {
        if (light.GetWorld3D() != world)
        {
            ClearLight(light);
            return;
        }
        bool affectsSurf = (light.LightCullMask & _owner.Layers) != 0;
        bool seenByEye = (light.Layers & eye.CullMask & ~PrivateLayers) != 0;
        uint instances = light.Layers & ~Capture;
        if (affectsSurf && seenByEye) instances |= Capture;
        uint illumination = light.LightCullMask & ~PrivateLayers;
        if (affectsSurf) illumination |= PrivateLayers;
        if (instances == light.Layers && illumination == light.LightCullMask) return;
        _borrowedLights.TryAdd(light, (light.Layers & Capture, light.LightCullMask & PrivateLayers));
        if (instances != light.Layers) light.Layers = instances;
        if (illumination != light.LightCullMask) light.LightCullMask = illumination;
    }

    internal void Restore()
    {
        RenderingServer.InstanceSetLayerMask(_owner.GetInstance(), _owner.Layers);
        foreach (var camera in _cameras) ClearCamera(camera);
        foreach (var light in _lights) ClearLight(light);
    }

    private void Register(Node node)
    {
        if (node is Camera3D camera) _cameras.Add(camera);
        if (node is Light3D light) _lights.Add(light);
    }

    private void Unregister(Node node)
    {
        if (node is Camera3D camera && _cameras.Remove(camera)) ClearCamera(camera);
        if (node is Light3D light && _lights.Remove(light)) ClearLight(light);
    }

    private void ClearCamera(Camera3D camera)
    {
        if (_borrowedCameras.Remove(camera, out uint saved))
            camera.CullMask = (camera.CullMask & ~NativeAuxiliary) | saved;
    }

    private void ClearLight(Light3D light)
    {
        if (!_borrowedLights.Remove(light, out var saved)) return;
        light.Layers = (light.Layers & ~Capture) | saved.Render;
        light.LightCullMask = (light.LightCullMask & ~PrivateLayers) | saved.Illuminate;
    }

    public void Dispose()
    {
        _tree.NodeAdded -= Register;
        _tree.NodeRemoved -= Unregister;
        Restore();
    }
}
