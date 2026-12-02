using Godot;
using System;

public interface ISettingsPage
{
    event Action Edited;
    void Capture(ConfigFile state);
    void Edit(ConfigFile state);
    void Write(ConfigFile state);
    void Validate(ConfigFile state) { }
    void Apply(ConfigFile state);
}
