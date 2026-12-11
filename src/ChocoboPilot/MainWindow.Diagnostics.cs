using ChocoboPilot.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace ChocoboPilot;

internal sealed partial class MainWindow
{
    private string report = "";
    private double reportAt = double.NegativeInfinity;

    private void DrawDiagnostics()
    {
        BeginCard("steering-test");
        CardTitle(FontAwesomeIcon.Gamepad, L.T("Teste de controle"));
        ImGui.TextWrapped(L.T("Na pista, cada botão segura um comando por 1 segundo, para conferir se o controle chega ao jogo. Fora da pista não faz nada."));
        using (Disabled(!RaceGame.InRace || race.Game.HookError != null))
        {
            if (ImGui.Button(L.T("Virar à esquerda"))) race.TestInput(Turn.Left, false);
            ImGui.SameLine();
            if (ImGui.Button(L.T("Virar à direita"))) race.TestInput(Turn.Right, false);
            ImGui.SameLine();
            if (ImGui.Button(L.T("Acelerar"))) race.TestInput(Turn.None, true);
            ImGui.SameLine();
            if (ImGui.Button(L.T("Pular"))) race.TestInput(Turn.None, false, true);
        }
        EndCard();

        BeginCard("report");
        CardTitle(FontAwesomeIcon.Stethoscope, L.T("Relatório"));
        if (race.Now - reportAt > .5) { report = race.Game.Report(race); reportAt = race.Now; }
        if (ImGui.Button(L.T("Copiar relatório"))) ImGui.SetClipboardText(report);
        ImGui.SameLine();
        ImGui.TextDisabled(L.T("Ajuda a completar a lista de objetos das pistas e a conferir o controle."));
        ImGui.InputTextMultiline("###report", ref report, 100_000, new System.Numerics.Vector2(-1, 360 * ImGuiHelpers.GlobalScale), ImGuiInputTextFlags.ReadOnly);
        EndCard();
    }
}
