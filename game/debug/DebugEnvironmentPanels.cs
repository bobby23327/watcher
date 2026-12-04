internal static class DebugEnvironmentPanels
{
    internal static DebugPanelDefinition[] Register(WatchStation station, DebugPanelActions actions) =>
    [
        DebugWeatherPanel.Register(station.Ocean, actions),
        DebugTimePanel.Register(station, actions),
        DebugSeaPanel.Register(station.Ocean, actions),
        DebugShorePanel.Register(station.Ocean.Sea),
        DebugMagneticPanel.Register(station, actions),
        DebugAudioPanel.Register(station.Audio)
    ];
}
