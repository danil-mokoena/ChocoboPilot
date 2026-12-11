using ChocoboPilot.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using System.Globalization;
using System.Numerics;

namespace ChocoboPilot;

internal sealed partial class MainWindow
{
    // Start / Stop and where things stand, on top of the race pages.
    private void DrawControl()
    {
        var scale = ImGuiHelpers.GlobalScale;
        BeginCard("control");
        var size = new Vector2(150 * scale, 34 * scale);
        if (race.Armed)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, (Danger * .55f) with { W = 1 });
            if (ImGui.Button(L.T("Parar") + "###stop", size)) race.Stop(L.T("pedido pelo jogador"));
            ImGui.PopStyleColor();
        }
        else
        {
            PushPrimaryButton();
            if (ImGui.Button(L.T("Iniciar") + "###start", size)) race.Start();
            ImGui.PopStyleColor(4);
        }
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(race.Armed ? Success : Muted, race.Status);
        if (RaceGame.InRace) Chip(L.T("na pista"), Gold);
        else if (RaceGame.Queued) Chip(L.T("na fila"), Gold);
        ImGui.SameLine();
        if (race.Game.HookError != null) Chip(L.T("controle indisponível"), Danger);
        if (race.Armed) { ImGui.SameLine(); Chip(L.T("{0} corridas nesta sessão", race.RacesRun), Muted); }
        ImGui.EndGroup();
        if (!race.Armed)
            ImGui.TextDisabled(L.T("Nada começa sozinho: o ChocoboPilot só age depois que você aperta Iniciar, e para quando você aperta Parar."));
        EndCard();
    }

    private void DrawRacePage()
    {
        var scale = ImGuiHelpers.GlobalScale;
        BeginCard("live");
        CardTitle(FontAwesomeIcon.FlagCheckered, L.T("Agora"));
        if (race.Snapshot is not { } s)
        {
            EmptyState(FontAwesomeIcon.Flag, RaceGame.InRace ? L.T("Esperando a largada…") : L.T("Fora da pista. Os dados aparecem quando a corrida começa."));
        }
        else
        {
            var (place, racers) = race.Game.Placing();
            var track = race.Game.TrackName();
            if (track.Length > 0) { ImGui.TextColored(Gold, track); ImGui.SameLine(); }
            if (racers > 0) ImGui.TextUnformatted(L.T("{0}º de {1}", place, racers));
            Meter(L.T("Percurso"), s.Progress, Gold, $"{s.Progress * 100:0}%");
            var reserve = Pilot.StaminaNeeded(s.Progress, config.Pilot());
            Meter(L.T("Stamina"), s.Stamina, s.Stamina > reserve ? Success : Danger, $"{s.Stamina * 100:0}%", reserve);
            ImGui.TextDisabled(L.T("A marca branca é a reserva que o piloto guarda para o resto da corrida."));
            ImGui.Spacing();
            ImGui.TextUnformatted(L.T("Velocidade: {0} y/s", s.Speed.ToString("0.0", CultureInfo.CurrentCulture)));
            ImGui.SameLine(260 * scale);
            ImGui.TextUnformatted(L.T("Antecipação: {0} ms", (int)(race.LeadSeconds * 1000)));
            ImGui.TextUnformatted(L.T("Item:")); ImGui.SameLine();
            if (s.HeldItem == 0) ImGui.TextDisabled(L.T("nenhum"));
            else ImGui.TextColored(Gold, race.Game.ItemName(s.HeldItem));
            ImGui.TextUnformatted(L.T("Habilidades:"));
            foreach (var a in s.Abilities)
            {
                ImGui.SameLine();
                Chip(race.Game.AbilityName(a.Id), !a.Active ? Muted : a.Used ? Muted with { W = .5f } : Success);
            }
            if (s.Abilities.Count == 0) { ImGui.SameLine(); ImGui.TextDisabled(L.T("nenhuma")); }
            if (s.Harmed) Chip(L.T("sofrendo um efeito negativo"), Danger);
            ImGui.Spacing();
            ImGui.TextDisabled(L.T("Decisão:"));
            ImGui.SameLine();
            ImGui.TextWrapped(race.Armed ? race.Command.Reason.Length > 0 ? race.Command.Reason : L.T("seguindo em frente") : L.T("você está pilotando"));
        }
        EndCard();
        DrawChocobo();
    }

    private void DrawChocobo()
    {
        BeginCard("chocobo");
        CardTitle(FontAwesomeIcon.Feather, L.T("Seu chocobo"));
        if (RaceGame.Chocobo() is not { } c)
        {
            ImGui.TextWrapped(L.T("Os dados do chocobo ainda não chegaram do servidor."));
            if (ImGui.Button(L.T("Carregar dados do chocobo"))) RaceGame.RequestChocobo();
        }
        else
        {
            ImGui.TextUnformatted(L.T("Rank {0}", c.Rank));
            ImGui.SameLine();
            ImGui.TextDisabled(L.T("treinos disponíveis: {0}", c.Sessions));
            Meter(L.T("Experiência"), c.ExperienceMax > 0 ? (float)c.Experience / c.ExperienceMax : 0, Gold, $"{c.Experience}/{c.ExperienceMax}");
            ImGui.TextDisabled(L.T("Velocidade {0} · Aceleração {1} · Resistência {2} · Stamina {3} · Astúcia {4}", c.Speed, c.Acceleration, c.Endurance, c.Stamina, c.Cunning));
            if (config.RankTarget > 0 && c.Rank >= config.RankTarget) Chip(L.T("rank alvo alcançado"), Success);
        }
        EndCard();
    }

    private void DrawDrivingPage()
    {
        BeginCard("driving");
        CardTitle(FontAwesomeIcon.Feather, L.T("Corrida"));
        var changed = false;
        var sprint = config.Sprint;
        if (ImGui.Checkbox(L.T("Sprint dentro do orçamento de stamina"), ref sprint)) { config.Sprint = sprint; changed = true; }
        Help(L.T("O piloto acelera enquanto a stamina estiver acima da reserva. A reserva diminui conforme a chegada se aproxima, e na reta final ele gasta tudo."));
        using (Disabled(!config.Sprint))
        {
            var reserve = (int)MathF.Round(config.StaminaReserve * 100);
            if (ImGui.SliderInt(L.T("Reserva de stamina") + "###reserve", ref reserve, 0, 90, "%d%%")) { config.StaminaReserve = reserve / 100f; changed = true; }
            var lather = config.AvoidLathered;
            if (ImGui.Checkbox(L.T("Aliviar o acelerador quando o chocobo estiver Lathered"), ref lather)) { config.AvoidLathered = lather; changed = true; }
            Help(L.T("Lathered: acima de uma velocidade escondida (que a Resistência aumenta), a stamina gasta muito mais rápido. O piloto solta o acelerador até a marca sumir, então corre logo abaixo desse limite. Na reta final ele gasta tudo."));
        }
        var items = config.UseItems;
        if (ImGui.Checkbox(L.T("Usar os itens pegos na pista"), ref items)) { config.UseItems = items; changed = true; }
        Help(L.T("Itens de stamina esperam a barra baixar; os outros são usados logo depois de pegos."));
        var abilities = config.UseAbilities;
        if (ImGui.Checkbox(L.T("Usar as habilidades do chocobo"), ref abilities)) { config.UseAbilities = abilities; changed = true; }
        Help(L.T("Cada habilidade na hora em que rende: Choco Cure com a barra baixa (sem desperdiçar cura), Esuna/Ease/Calm quando o chocobo sofre o efeito, Steal sem item na mão, Super Sprint na reta final, Dash e as de campo depois da largada."));
        using (Disabled(!config.UseAbilities))
        {
            var cure = (int)MathF.Round(config.CureAt * 100);
            if (ImGui.SliderInt(L.T("Usar Choco Cure com a stamina em") + "###cure", ref cure, 5, 90, "%d%%")) { config.CureAt = cure / 100f; changed = true; }
        }
        var dodge = config.Dodge;
        if (ImGui.Checkbox(L.T("Desviar de armadilhas, lentidão e monstros"), ref dodge)) { config.Dodge = dodge; changed = true; }
        var collect = config.Collect;
        if (ImGui.Checkbox(L.T("Ir buscar baús e bônus"), ref collect)) { config.Collect = collect; changed = true; }
        var jump = config.Jump;
        if (ImGui.Checkbox(L.T("Pular"), ref jump)) { config.Jump = jump; changed = true; }
        Help(L.T("Pula por cima de armadilhas e lentidão que ainda estejam no caminho quando chegam perto, e pula para pegar os baús dourados, que ficam no ar."));
        Help(L.T("Só quando não há perigo no caminho. Desviar sempre vem antes de pegar."));
        var swap = config.SwapTurnKeys;
        if (ImGui.Checkbox(L.T("Inverter esquerda/direita"), ref swap)) { config.SwapTurnKeys = swap; changed = true; }
        Help(L.T("Só se o chocobo virar para o lado errado (vai para cima dos painéis roxos e foge dos azuis). Confira em Diagnóstico com \"Virar à esquerda\"."));
        var markers = config.ShowMarkers;
        if (ImGui.Checkbox(L.T("Marcar a pista"), ref markers)) { config.ShowMarkers = markers; changed = true; }
        ImGui.SameLine(); Chip(L.T("armadilha"), TrackMarkers.TrapRed);
        ImGui.SameLine(); Chip(L.T("lentidão"), TrackMarkers.SlowPurple);
        ImGui.SameLine(); Chip(L.T("monstro"), TrackMarkers.MonsterOrange);
        ImGui.SameLine(); Chip(L.T("baú"), TrackMarkers.PickupGold);
        EndCard();

        BeginCard("lag");
        CardTitle(FontAwesomeIcon.Stopwatch, L.T("Compensação de atraso"));
        ImGui.TextWrapped(L.T("Entre ver um obstáculo e o servidor aceitar a virada passa um tempo: ping, quadros e o próprio jogo. A antecipação faz o piloto reagir esse tanto antes."));
        var auto = config.AutoLead;
        if (ImGui.Checkbox(L.T("Aprender sozinho"), ref auto)) { config.AutoLead = auto; changed = true; }
        Help(L.T("Quando um desvio ainda termina em batida, ele passa a reagir mais cedo; depois de vários desvios limpos, alivia um pouco. Nada é medido pela rede."));
        if (config.AutoLead)
        {
            ImGui.TextUnformatted(L.T("Antecipação aprendida: {0} ms", race.Lag.LeadMs));
            ImGui.SameLine();
            ImGui.TextDisabled(L.T("({0} desvios limpos, {1} batidas nesta sessão)", race.Lag.CleanDodges, race.Lag.Hits));
            if (ImGui.Button(L.T("Recomeçar o aprendizado"))) { race.Lag.Load(LagCompensator.Default); config.LearnedLeadMs = LagCompensator.Default; changed = true; }
        }
        else
        {
            var lead = config.LeadMs;
            if (ImGui.SliderInt(L.T("Antecipação") + "###lead", ref lead, LagCompensator.Min, LagCompensator.Max, "%d ms")) { config.LeadMs = lead; changed = true; }
            ImGui.TextDisabled(L.T("Comece perto do seu ping. Se ele ainda bate nas armadilhas, aumente; se desvia cedo demais, diminua."));
        }
        EndCard();
        if (changed) config.Save();
    }

    private void DrawSessionPage()
    {
        var changed = false;
        BeginCard("queue");
        CardTitle(FontAwesomeIcon.Redo, L.T("Fila"));
        var queue = config.Queue;
        if (ImGui.Checkbox(L.T("Entrar na fila pelo Duty Finder"), ref queue)) { config.Queue = queue; changed = true; }
        Help(L.T("Desligado: o piloto só corre as corridas em que você mesmo entrar."));
        using (Disabled(!config.Queue))
        {
            var duties = race.Game.Duties;
            var current = race.Game.Duty(config.DutyId);
            if (ImGui.BeginCombo(L.T("Corrida"), current?.Name ?? L.T("nenhuma encontrada")))
            {
                foreach (var d in duties)
                    if (ImGui.Selectable(d.Name, d.Id == current?.Id)) { config.DutyId = d.Id; changed = true; }
                ImGui.EndCombo();
            }
            var repeat = config.Repeat;
            if (ImGui.Checkbox(L.T("Repetir até parar"), ref repeat)) { config.Repeat = repeat; changed = true; }
            Help(L.T("Desligado: corre uma vez e para."));
        }
        EndCard();

        BeginCard("stops");
        CardTitle(FontAwesomeIcon.StopCircle, L.T("Quando parar"));
        var rank = config.RankTarget;
        if (ImGui.SliderInt(L.T("Rank alvo") + "###rank", ref rank, 0, 50, rank == 0 ? L.T("sem alvo") : "%d")) { config.RankTarget = rank; changed = true; }
        Help(L.T("Para quando o chocobo chega a este rank. 0 = nunca para pelo rank."));
        var max = config.MaxRaces;
        if (ImGui.InputInt(L.T("Limite de corridas") + "###max", ref max)) { config.MaxRaces = Math.Clamp(max, 0, 999); changed = true; }
        Help(L.T("0 = sem limite."));
        ImGui.TextDisabled(L.T("Também para no logout, ao apertar Parar ou com /chocobopilot stop. Ao logar de novo, nada recomeça sozinho."));
        EndCard();
        if (changed) config.Save();
    }

    private void DrawHistoryPage()
    {
        BeginCard("history");
        CardTitle(FontAwesomeIcon.History, L.T("Últimas corridas"));
        if (config.History.Count == 0) { EmptyState(FontAwesomeIcon.FlagCheckered, L.T("Nenhuma corrida ainda.")); EndCard(); return; }
        if (ImGui.BeginTable("races", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn(L.T("Quando"));
            ImGui.TableSetupColumn(L.T("Pista"));
            ImGui.TableSetupColumn(L.T("Posição"));
            ImGui.TableSetupColumn(L.T("Experiência"));
            ImGui.TableSetupColumn(L.T("Antecipação"));
            ImGui.TableHeadersRow();
            foreach (var r in config.History)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(r.FinishedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(r.Track);
                ImGui.TableNextColumn();
                if (r.Racers > 0) ImGui.TextColored(r.Place == 1 ? Gold : ImGui.GetStyle().Colors[(int)ImGuiCol.Text], L.T("{0}º de {1}", r.Place, r.Racers));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(r.ExpGained > 0 ? "+" + r.ExpGained : "–");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(r.LeadMs + " ms");
            }
            ImGui.EndTable();
        }
        var wins = config.History.Count(r => r.Place == 1);
        ImGui.TextDisabled(L.T("{0} vitórias em {1} corridas", wins, config.History.Count));
        if (ImGui.Button(L.T("Limpar histórico"))) { config.History.Clear(); config.Save(); }
        EndCard();
    }

    private readonly struct DisabledScope : IDisposable
    {
        private readonly bool active;
        public DisabledScope(bool active) { this.active = active; if (active) ImGui.BeginDisabled(); }
        public void Dispose() { if (active) ImGui.EndDisabled(); }
    }
    private static DisabledScope Disabled(bool disabled) => new(disabled);
}
