using ChocoboPilot.Core;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace ChocoboPilot;

public sealed class Plugin : IDalamudPlugin
{
    private const string Usage = "/chocobopilot | start | stop | status";
    private readonly Configuration config;
    private readonly RaceService race;
    private readonly MainWindow window;
    private readonly TrackMarkers markers;
    private DateTime lastError = DateTime.MinValue;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Services>();
        config = pluginInterface.GetPluginConfig() as Configuration ?? new();
        if (config.Migrate()) config.Save();
        Localization.Apply(config.Language);
        race = new(config);
        window = new(config, race);
        markers = new(config, race);
        Services.Commands.AddHandler("/chocobopilot", new CommandInfo(OnCommand) { HelpMessage = Usage });
        Services.Framework.Update += Update;
        Services.Plugin.UiBuilder.Draw += markers.Draw;
        Services.Plugin.UiBuilder.Draw += window.Draw;
        Services.Plugin.UiBuilder.OpenMainUi += window.Open;
        Services.Plugin.UiBuilder.OpenConfigUi += window.Open;
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "": window.Toggle(); break;
            case "start": race.Start(); break;
            case "stop": race.Stop(L.T("pedido pelo jogador")); break;
            case "status": Services.Chat.Print("ChocoboPilot: " + race.Status); break;
            default: Services.Chat.Print(Usage); break;
        }
    }

    private void Update(IFramework framework)
    {
        try { race.Update(); }
        catch (Exception ex)
        {
            race.Stop(ex.Message);
            if (DateTime.UtcNow - lastError > TimeSpan.FromSeconds(10)) { lastError = DateTime.UtcNow; Services.Log.Error(ex, "ChocoboPilot update failed"); }
        }
    }

    public void Dispose()
    {
        Services.Framework.Update -= Update;
        Services.Plugin.UiBuilder.Draw -= markers.Draw;
        Services.Plugin.UiBuilder.Draw -= window.Draw;
        Services.Plugin.UiBuilder.OpenMainUi -= window.Open;
        Services.Plugin.UiBuilder.OpenConfigUi -= window.Open;
        Services.Commands.RemoveHandler("/chocobopilot");
        race.Dispose();
    }
}
