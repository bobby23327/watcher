using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

public partial class IslandHlodAudit
{
    private enum Tier { None, Far, Mid, Near }

    private readonly record struct Presentation(Tier Desired, Tier Displayed, bool NearReady, bool MidReady,
        bool FarReady, bool IsTransitioning, float MidCoverage)
    {
        internal bool IsReady => Displayed switch
        {
            Tier.Far => FarReady,
            Tier.Mid => MidReady,
            Tier.Near => NearReady,
            _ => false
        };

        internal bool IsSettled => IsReady && Desired == Displayed && !IsTransitioning;
        internal bool IsFarMidBlend => IsTransitioning && MidCoverage is > 0f and < 1f && Desired != Tier.Near;
    }

    private sealed class CoastPresentationProbe
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly string[] HomeVisuals =
            ["BasaltIsland", "Harbour", "CoastalDetails", "LighthouseSite", "Instruments", "StormFixtures"];
        private readonly Main _main;
        private readonly VoyageStreaming _stream;
        private readonly MethodInfo _getStatus;
        private readonly Action<string, bool> _setVisibility;
        private readonly PropertyInfo[] _statusProperties;

        internal CoastPresentationProbe(Main main, bool baseline)
        {
            _main = main;
            _stream = main.Voyage.GetNode<VoyageStreaming>("Sectors");
            // The same replay is built against the before and after revisions.
            _getStatus = typeof(VoyageStreaming).GetMethod("GetHlodStatus", InstanceMembers, [typeof(string)]);
            if (baseline && _getStatus == null) return;
            if (baseline || _getStatus == null)
                throw new InvalidOperationException("Select baseline mode only for an assembly predating island HLOD.");
            _setVisibility = RequireVisibilityHook();
            _statusProperties = Enum.GetNames<StatusField>().Select(RequireStatusProperty).ToArray();
        }

        internal VoyageCoastDefinition Definition(string id) => _main.Voyage.Chart.Coasts.Single(coast => coast.Id == id);

        internal bool RequiredReady(Vector2 point) => _stream.RequiredReady(point);

        private enum StatusField { Desired, Displayed, NearReady, MidReady, FarReady, IsTransitioning, MidCoverage }

        private PropertyInfo RequireStatusProperty(string name) => _getStatus.ReturnType.GetProperty(name, InstanceMembers)
            ?? throw new MissingMemberException(_getStatus.ReturnType.FullName, name);

        private Action<string, bool> RequireVisibilityHook() =>
            (typeof(VoyageStreaming).GetMethod("SetHlodProbeVisibility", InstanceMembers, [typeof(string), typeof(bool)])
                ?? throw new MissingMethodException(nameof(VoyageStreaming), "SetHlodProbeVisibility"))
            .CreateDelegate<Action<string, bool>>(_stream);

        internal Presentation Read(string id)
        {
            if (_getStatus == null) return ReadBaseline(Definition(id));
            var status = _getStatus.Invoke(_stream, [id])
                ?? throw new InvalidOperationException($"Missing HLOD presentation for {id}.");
            return new(ReadTier(status, StatusField.Desired), ReadTier(status, StatusField.Displayed),
                Read<bool>(status, StatusField.NearReady), Read<bool>(status, StatusField.MidReady),
                Read<bool>(status, StatusField.FarReady), Read<bool>(status, StatusField.IsTransitioning),
                Read<float>(status, StatusField.MidCoverage));
        }

        private Tier ReadTier(object status, StatusField field) => Enum.Parse<Tier>(Read<object>(status, field).ToString());

        private T Read<T>(object status, StatusField field) => (T)_statusProperties[(int)field].GetValue(status);

        private Presentation ReadBaseline(VoyageCoastDefinition coast)
        {
            if (IsHome(coast)) return new(Tier.Near, Tier.Near, true, false, false, false, 0f);
            var terrain = FindScene(coast.CollisionAndTerrain);
            var facilities = FindScene(coast.Facilities);
            var proxy = FindScene(coast.Proxy);
            bool nearReady = terrain != null && (string.IsNullOrEmpty(coast.Facilities) || facilities != null);
            var displayed = terrain?.IsVisibleInTree() == true ? Tier.Near
                : proxy?.IsVisibleInTree() == true ? Tier.Far : Tier.None;
            return new(displayed, displayed, nearReady, false, proxy != null, false, 0f);
        }

        private bool IsHome(VoyageCoastDefinition coast) => coast.Id == _main.Voyage.Chart.HomeBerth.Id;

        private Node3D FindScene(string path) => string.IsNullOrEmpty(path) ? null
            : _stream.GetChildren().OfType<Node3D>().FirstOrDefault(node => node.SceneFilePath == path);

        internal Func<IDisposable> VisibilityProbe(string id)
        {
            if (_setVisibility != null) return () => new VisibilityScope(() => _setVisibility(id, false), () => _setVisibility(id, true));
            var geometry = BaselineGeometry(Definition(id));
            return () => new VisibilityScope(
                () => Array.ForEach(geometry, static node => node.Hide()),
                () => Array.ForEach(geometry, static node => node.Show()));
        }

        private GeometryInstance3D[] BaselineGeometry(VoyageCoastDefinition coast)
        {
            var geometry = BaselineRoots(coast).Where(root => root?.IsVisibleInTree() == true)
                .SelectMany(static root => root.FindChildren("*", "GeometryInstance3D", true, false)
                    .OfType<GeometryInstance3D>().Prepend(root as GeometryInstance3D))
                .Where(static node => node?.IsVisibleInTree() == true).ToArray();
            if (geometry.Length == 0)
                throw new InvalidOperationException($"The baseline {coast.Id} presentation has no visible geometry to probe.");
            return geometry;
        }

        private IEnumerable<Node3D> BaselineRoots(VoyageCoastDefinition coast) => IsHome(coast)
            ? HomeVisuals.Select(path => _main.Station.GetNodeOrNull<Node3D>(path))
            : new[] { FindScene(coast.CollisionAndTerrain), FindScene(coast.Facilities), FindScene(coast.Proxy) };
    }

    private sealed class VisibilityScope(Action hide, Action restore) : IDisposable
    {
        private readonly Action _restore = Hide(hide, restore);

        private static Action Hide(Action hide, Action restore)
        {
            hide();
            return restore;
        }

        public void Dispose() => _restore();
    }
}
