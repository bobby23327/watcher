using Godot;
using System;
using System.Runtime.InteropServices;

internal static class StartupNativeStatus
{
    private const string Feature = "watcher_native_startup";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetAppearanceCallback(int chinese, int textScalePercent);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FinishCallback();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate long RequiredReadyCallback();

    private static class Api
    {
        internal static readonly SetAppearanceCallback SetAppearance = Load<SetAppearanceCallback>("watcher_startup_set_appearance");
        internal static readonly FinishCallback Finish = Load<FinishCallback>("watcher_startup_finish");
        internal static readonly RequiredReadyCallback RequiredReady = Load<RequiredReadyCallback>("watcher_startup_required_ready_qpc");

        private static T Load<T>(string symbol) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(
            NativeLibrary.GetExport(NativeLibrary.GetMainProgramHandle(), symbol));
    }

    private static bool _finished;
    private static bool Supported => OS.HasFeature("release") && OS.HasFeature(Feature) &&
        DisplayServer.GetName() == "Windows" && RenderingServer.GetCurrentRenderingDriverName() == "d3d12";
    internal static bool IsActive => Supported && !_finished;

    internal static void SetAppearance(UiLanguage language, float textScale) =>
        Api.SetAppearance(language == UiLanguage.Chinese ? 1 : 0, Mathf.RoundToInt(textScale * 100f));

    internal static void Finish()
    {
        if (!IsActive) return;
        _finished = true;
        Api.Finish();
    }

    internal static long RequiredReadyTimestamp => Supported ? Api.RequiredReady() : 0;
}
