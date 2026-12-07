using Godot;
using System;
using System.Collections.Generic;

internal sealed class ShoreSprayViewLayers : IDisposable
{
    // Bits above the twenty public layers keep the shared-world capture out of ordinary cameras.
    internal enum Source { Coast, Launch }
    private const uint CoastCapture = 1u << 21, CoastAuxiliary = 1u << 23;
    private const uint LaunchCapture = 1u << 26, LaunchAuxiliary = 1u << 27;
    internal const uint CaptureMask = CoastCapture | LaunchCapture;
    internal const uint PrimaryMist = 1u << 28;
    private const uint AuxiliaryMask = CoastAuxiliary | LaunchAuxiliary;
    private const uint ObserverMask = AuxiliaryMask | PrimaryMist;
    private const uint PrivateLayers = CaptureMask | ObserverMask;

    internal struct VisibleSources
    {
        private uint _coast, _launch;
        internal readonly bool IsEmpty => (_coast | _launch) == 0;

        internal bool TryInclude(Source source, uint layers) => source switch
        {
            Source.Coast => TryShareLayer(ref _coast, layers),
            Source.Launch => TryShareLayer(ref _launch, layers),
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };

        private static bool TryShareLayer(ref uint existing, uint layers)
        {
            if (layers == 0) return true;
            if (existing != 0 && existing != layers) return false;
            existing = layers;
            return true;
        }

        internal readonly uint CaptureFor(uint mask) =>
            Overlap(mask, _coast, CoastCapture) | Overlap(mask, _launch, LaunchCapture);

        internal readonly uint AuxiliaryFor(uint mask) =>
            Overlap(mask, _coast, CoastAuxiliary) | Overlap(mask, _launch, LaunchAuxiliary);

        internal readonly uint MistFor(uint mask) => Overlap(mask, _coast, PrimaryMist);

        private static uint Overlap(uint mask, uint visible, uint layer) => (mask & visible) == 0 ? 0 : layer;
    }

    internal static uint CaptureLayer(Source source) => source == Source.Coast ? CoastCapture : LaunchCapture;
    internal static uint AuxiliaryLayer(Source source) => source == Source.Coast ? CoastAuxiliary : LaunchAuxiliary;

    private readonly SceneTree _tree;
    private readonly HashSet<Camera3D> _cameras = new();
    private readonly HashSet<Light3D> _lights = new();
    private readonly Dictionary<Light3D, (uint Render, uint Illuminate)> _borrowedLights = new();
    private readonly Dictionary<Camera3D, uint> _borrowedCameras = new();

    internal ShoreSprayViewLayers(SceneTree tree)
    {
        _tree = tree;
        foreach (var camera in _tree.Root.FindChildren("*", "Camera3D", true, false)) Register(camera);
        foreach (var light in _tree.Root.FindChildren("*", "Light3D", true, false)) Register(light);
        _tree.NodeAdded += Register;
        _tree.NodeRemoved += Unregister;
    }

    internal void Apply(Camera3D eye, Camera3D capture, VisibleSources visible, bool nativeMist)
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
            uint publicMask = camera.CullMask & ~PrivateLayers;
            uint native = camera == eye ? (nativeMist ? visible.MistFor(publicMask) : 0) : visible.AuxiliaryFor(publicMask);
            uint mask = (camera.CullMask & ~ObserverMask) | native;
            if (mask == camera.CullMask) continue;
            _borrowedCameras.TryAdd(camera, camera.CullMask & ObserverMask);
            camera.CullMask = mask;
        }
        foreach (var light in _lights) SetLightLayers(light, eye, world, visible, nativeMist);
    }

    private void SetLightLayers(Light3D light, Camera3D eye, World3D world, VisibleSources visible, bool nativeMist)
    {
        if (light.GetWorld3D() != world)
        {
            ClearLight(light);
            return;
        }
        bool seenByEye = (light.Layers & eye.CullMask & ~PrivateLayers) != 0;
        uint publicMask = light.LightCullMask & ~PrivateLayers;
        uint capture = visible.CaptureFor(publicMask);
        uint instances = (light.Layers & ~CaptureMask) | (seenByEye ? capture : 0);
        uint illumination = publicMask | capture | visible.AuxiliaryFor(publicMask);
        if (nativeMist) illumination |= visible.MistFor(publicMask);
        if (instances == light.Layers && illumination == light.LightCullMask) return;
        _borrowedLights.TryAdd(light, (light.Layers & CaptureMask, light.LightCullMask & PrivateLayers));
        if (instances != light.Layers) light.Layers = instances;
        if (illumination != light.LightCullMask) light.LightCullMask = illumination;
    }

    internal void Restore()
    {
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
            camera.CullMask = (camera.CullMask & ~ObserverMask) | saved;
    }

    private void ClearLight(Light3D light)
    {
        if (!_borrowedLights.Remove(light, out var saved)) return;
        light.Layers = (light.Layers & ~CaptureMask) | saved.Render;
        light.LightCullMask = (light.LightCullMask & ~PrivateLayers) | saved.Illuminate;
    }

    public void Dispose()
    {
        _tree.NodeAdded -= Register;
        _tree.NodeRemoved -= Unregister;
        Restore();
    }
}
