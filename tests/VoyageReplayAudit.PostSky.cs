using Godot;
using System;
using System.Globalization;
using System.Threading;

internal sealed partial class VoyageReplayAudit
{
    private const string PostSkyColumns = ",post_sky_frame,post_sky_ms,contact_ms,aerial_ms,prepare_depth_ms,trace_ms,aurora_ms,cloud_resolve_ms,msaa_resolve_ms";
    private const string PostSkyMarker = "Process Post Sky Compositor Effects";
    private const double NanosecondsPerMillisecond = 1_000_000d;
    private sealed record PostSkySample(ulong Frame, ulong Total, ulong Contact, ulong Aerial,
        ulong PrepareDepth, ulong Trace, ulong Aurora, ulong Resolve, ulong Msaa);

    private RenderingDevice _postSkyDevice;
    private ulong _lastPostSkyFrame = ulong.MaxValue;
    private PostSkySample _postSkySample;

    private void MeasurePostSky(MaritimeLight light)
    {
        _postSkyDevice = RenderingServer.GetRenderingDevice()
            ?? throw new NotSupportedException("Post Sky timing requires Forward+.");
        light.MeasurePostSky();
    }

    private void ReadPostSky()
    {
        ulong frame = _postSkyDevice.GetCapturedTimestampsFrame();
        if (frame == _lastPostSkyFrame) return;
        _lastPostSkyFrame = frame;
        var count = _postSkyDevice.GetCapturedTimestampsCount();
        uint start = count;
        PostSkySample last = null;
        for (uint i = 0; i < count; i++)
        {
            string tag = _postSkyDevice.GetCapturedTimestampName(i);
            if (tag == PostSkyMarker) start = i;
            if (start < i && tag == CloudRenderGpu.MsaaEnd && i + 1 < count)
            {
                // The root is submitted after its reflected subviewports.
                last = ReadPostSkyPass(frame, start, i);
                start = count;
            }
        }
        if (last != null) Interlocked.Exchange(ref _postSkySample, last);
    }

    private PostSkySample ReadPostSkyPass(ulong frame, uint begin, uint end)
    {
        ulong contact = 0, aerial = 0, depth = 0, trace = 0, aurora = 0, resolve = 0, msaa = 0, previous = 0;
        for (uint i = begin + 1; i <= end; i++)
        {
            string tag = _postSkyDevice.GetCapturedTimestampName(i);
            if (!tag.StartsWith("watcher.", StringComparison.Ordinal)) continue;
            ulong now = _postSkyDevice.GetCapturedTimestampGpuTime(i);
            switch (tag)
            {
                case SolarContactShadows.TimingEnd: contact = now - previous; break;
                case MaritimeAerialPerspective.TimingEnd: aerial = now - previous; break;
                case CloudRenderGpu.DepthEnd: depth = now - previous; break;
                case CloudRenderGpu.TraceEnd: trace = now - previous; break;
                case CloudRenderGpu.AuroraEnd: aurora = now - previous; break;
                case CloudRenderGpu.CompositeEnd: resolve = now - previous; break;
                case CloudRenderGpu.MsaaEnd: msaa = now - previous; break;
            }
            previous = now;
        }
        ulong total = _postSkyDevice.GetCapturedTimestampGpuTime(end + 1) - _postSkyDevice.GetCapturedTimestampGpuTime(begin);
        return new(frame, total, contact, aerial, depth, trace, aurora, resolve, msaa);
    }

    private void AppendPostSky()
    {
        var sample = Interlocked.Exchange(ref _postSkySample, null);
        if (sample == null)
        {
            _rows.Append(",,,,,,,,,");
            return;
        }
        _rows.Append(CultureInfo.InvariantCulture,
            $",{sample.Frame},{Ms(sample.Total):F6},{Ms(sample.Contact):F6},{Ms(sample.Aerial):F6},{Ms(sample.PrepareDepth):F6}");
        _rows.Append(CultureInfo.InvariantCulture,
            $",{Ms(sample.Trace):F6},{Ms(sample.Aurora):F6},{Ms(sample.Resolve):F6},{Ms(sample.Msaa):F6}");
    }

    private static double Ms(ulong nanoseconds) => nanoseconds / NanosecondsPerMillisecond;
}
