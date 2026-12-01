using System;
using System.IO;
using System.Threading;
using VoK.Sdk;
using VoK.Sdk.Ddo;

namespace VoK.BuffBot;

[PluginId("2b33003c-5e26-40b2-9097-b14c2e7c66ca")]
[PluginName("Buff Bot")]
[PluginIcon("Icon.png")]
public sealed class Dh5Plugin : IPlugin
{
    public const string UpdateSourceUrl = "https://github.com/Hagaygur/Buff-Bot/releases/latest/download/plugin.metadata";

    private Dh5BuffEngine? _engine;
    private Dh5BuffBotUi? _ui;
    private string _settingsFolder = DefaultSettingsFolder();

    // Icon is embedded via [PluginIcon("Icon.png")] so DH 5 displays it before plugin load.
    public byte[]? ToolbarImage => null!;

    // Explicitly override IPlugin.WindowVisible (default interface impl ignores sets and returns true).
    public bool WindowVisible { get; set; } = false;

    internal Dh5BuffEngine? Engine => Volatile.Read(ref _engine);

    internal string SettingsFolder
    {
        get
        {
            string current = Volatile.Read(ref _settingsFolder);
            if (!string.IsNullOrWhiteSpace(current))
                return current;

            string fallback = DefaultSettingsFolder();
            Volatile.Write(ref _settingsFolder, fallback);
            return fallback;
        }
        set => Volatile.Write(ref _settingsFolder, string.IsNullOrWhiteSpace(value) ? DefaultSettingsFolder() : value);
    }

    internal static string DefaultSettingsFolder()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Path.GetTempPath();

        return Path.Combine(localAppData, "DungeonHelperData", "plugins", "Buff Bot");
    }

    public void Initialize(IDdoGameDataProvider gameDataProvider, IDdoEventProvider eventProvider, string pluginFolder)
    {
        ArgumentNullException.ThrowIfNull(gameDataProvider);
        ArgumentNullException.ThrowIfNull(eventProvider);

        Interlocked.Exchange(ref _ui, null)?.Dispose();
        Interlocked.Exchange(ref _engine, null)?.Dispose();

        string resolvedFolder = string.IsNullOrWhiteSpace(pluginFolder)
            ? SettingsFolder
            : pluginFolder;
        SettingsFolder = resolvedFolder;

        var engine = new Dh5BuffEngine(gameDataProvider, eventProvider, resolvedFolder);
        var ui = new Dh5BuffBotUi(this, engine);
        Volatile.Write(ref _engine, engine);
        Volatile.Write(ref _ui, ui);
    }

    public void ClientFrameStep()
    {
        // Strictly non-blocking: world polling runs on Dh5BuffEngine's async ThreadPool timer
        // so frame-marshaled SDK calls can never deadlock DDO's client loop.
    }

    public void ImGui_Render()
    {
        var ui = Volatile.Read(ref _ui);
        if (ui is null)
            return;

        ui.RenderFrame();
    }

    public bool ResetUi()
    {
        var engine = Volatile.Read(ref _engine);
        if (engine is null)
            return false;

        engine.ResetHudPosition();
        return true;
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _ui, null)?.Dispose();
        Interlocked.Exchange(ref _engine, null)?.Dispose();
    }
}
