using ChocoboPilot.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using System.Numerics;
using System.Reflection;

namespace ChocoboPilot;

internal sealed partial class MainWindow(Configuration config, RaceService race)
{
    private enum Page { Race, Driving, Session, History, Diagnostics, About, Settings }
    private Page page;
    private bool open;
    private static readonly string Version = typeof(Plugin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(Plugin).Assembly.GetName().Version!.ToString(3);
    private readonly ISharedImmediateTexture logo = Services.Textures.GetFromManifestResource(Assembly.GetExecutingAssembly(), "ChocoboPilot.Assets.logo.png");
    private readonly ISharedImmediateTexture cat = Services.Textures.GetFromManifestResource(Assembly.GetExecutingAssembly(), "ChocoboPilot.Assets.cat.png");
    private static readonly Stack<(Vector2 Origin, float Width)> cards = new();

    public void Open() => open = true;
    public void Toggle() => open = !open;

    public void Draw()
    {
        if (!open) return;
        theme = UiTheme.Find(config.Theme);
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowSize(new Vector2(960, 700) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(760, 500) * scale, new(float.MaxValue, float.MaxValue));
        PushTheme();
        try
        {
            if (ImGui.Begin("ChocoboPilot###ChocoboPilotMain", ref open, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            { PaintClassicBackground(true); DrawShell(); }
            ImGui.End();
        }
        finally { ImGui.PopStyleColor(20); ImGui.PopStyleVar(5); }
    }

    private void DrawShell()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.BeginChild("navigation", new Vector2(176 * scale, 0), false);
        CenterNext(58 * scale);
        if (logo.TryGetWrap(out var texture, out _)) ImGui.Image(texture.Handle, new(58 * scale)); else ImGui.Dummy(new(58 * scale));
        CenteredText("C H O C O B O P I L O T", 170 * scale);
        CenteredText("By Mokoena", 170 * scale);
        ImGui.Spacing(); ImGui.Separator();
        NavSection(L.T("CORRIDA"));
        NavItem(Page.Race, FontAwesomeIcon.FlagCheckered, L.T("Corrida"));
        NavItem(Page.Driving, FontAwesomeIcon.Feather, L.T("Pilotagem"));
        NavItem(Page.Session, FontAwesomeIcon.Redo, L.T("Fila"));
        NavItem(Page.History, FontAwesomeIcon.History, L.T("Histórico"));
        NavItem(Page.Diagnostics, FontAwesomeIcon.Stethoscope, L.T("Diagnóstico"));
        var navRow = 32 * scale + ImGui.GetStyle().ItemSpacing.Y;
        var footer = navRow * 2 + ImGui.GetTextLineHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 3;
        if (ImGui.GetContentRegionAvail().Y > footer) ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetContentRegionAvail().Y - footer);
        NavItem(Page.About, FontAwesomeIcon.Heart, L.T("Sobre"));
        NavItem(Page.Settings, FontAwesomeIcon.Cog, L.T("Configurações"));
        ImGui.Separator();
        ImGui.TextDisabled(Version);
        ImGui.EndChild();
        ImGui.SameLine();
        var margin = CardPadding * scale;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + margin);
        ImGui.BeginChild("page", new Vector2(-margin, 0), false);
        ImGui.PushItemWidth(Math.Min(260 * scale, ImGui.GetContentRegionAvail().X * .5f));
        if (page is Page.Race or Page.Driving or Page.Session) DrawControl();
        switch (page)
        {
            case Page.Race: PageTitle(L.T("Corrida"), L.T("A corrida como o ChocoboPilot a vê: stamina, item, habilidades e o que ele está decidindo agora.")); DrawRacePage(); break;
            case Page.Driving: PageTitle(L.T("Pilotagem"), L.T("Como o piloto corre: sprint, itens, habilidades, desvios e a antecipação que compensa o seu ping.")); DrawDrivingPage(); break;
            case Page.Session: PageTitle(L.T("Fila"), L.T("Que corrida entrar, quantas vezes e quando parar.")); DrawSessionPage(); break;
            case Page.History: PageTitle(L.T("Histórico"), L.T("As últimas corridas, guardadas só neste computador.")); DrawHistoryPage(); break;
            case Page.Diagnostics: PageTitle(L.T("Diagnóstico"), L.T("O que o ChocoboPilot lê do jogo, para conferir antes de deixá-lo correr.")); DrawDiagnostics(); break;
            case Page.About: DrawAbout(); break;
            case Page.Settings: PageTitle(L.T("Configurações"), L.T("Idioma e aparência.")); DrawSettings(); break;
        }
        ImGui.PopItemWidth();
        ImGui.EndChild();
    }

    private void DrawSettings()
    {
        BeginCard("language");
        var language = Math.Max(0, Array.IndexOf(Localization.Codes, config.Language));
        ImGui.SetNextItemWidth(240 * ImGuiHelpers.GlobalScale);
        if (ImGui.Combo(L.T("Idioma"), ref language, Localization.Names, Localization.Names.Length))
        { config.Language = Localization.Codes[language]; Localization.Apply(config.Language); config.Save(); }
        ImGui.TextWrapped(L.T("Auto usa o idioma do cliente. Português (Brasil) e espanhol são escolhas manuais. Nomes de corridas, itens e habilidades seguem sempre o idioma do cliente."));
        EndCard();
        DrawAppearanceSettings();
    }

    // Same layout as FatePilot's About: logo and name, tagline, the cat portrait and the Ko-fi button.
    private void DrawAbout()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        CenterNext(230 * scale);
        ImGui.BeginGroup();
        if (logo.TryGetWrap(out var texture, out _)) ImGui.Image(texture.Handle, new(42 * scale)); else ImGui.Dummy(new(42 * scale));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Gold, "C H O C O B O P I L O T");
        ImGui.TextDisabled("By Mokoena");
        ImGui.EndGroup();
        ImGui.EndGroup();
        ImGui.Spacing();
        CenteredText(L.T("Kweh até a linha de chegada. Você aperta Iniciar, ele cuida do resto."), 550 * scale);
        ImGui.Spacing();
        var portraitSize = new Vector2(192 * scale);
        CenterNext(portraitSize.X);
        var portraitPosition = ImGui.GetCursorScreenPos();
        if (cat.TryGetWrap(out var catTexture, out _))
            ImGui.GetWindowDrawList().AddImageRounded(catTexture.Handle, portraitPosition, portraitPosition + portraitSize,
                Vector2.Zero, Vector2.One, 0xFFFFFFFF, 14 * scale);
        ImGui.Dummy(portraitSize);
        ImGui.Spacing();
        var supportWidth = Dalamud.Interface.Components.ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Heart, "Buy my cat a treat");
        CenterNext(supportWidth);
        ImGui.PushStyleColor(ImGuiCol.Button, (Gold * .42f) with { W = 1 });
        if (Dalamud.Interface.Components.ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Heart, "Buy my cat a treat"))
            Dalamud.Utility.Util.OpenLink("https://ko-fi.com/mokoena");
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("ko-fi.com/mokoena");
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        CenteredText(L.T("Configurações locais. Sem telemetria própria, conta ou envio de dados pelo ChocoboPilot."), 560 * scale);
        ImGui.PopStyleColor();
        ImGui.Spacing();
        if (ImGui.CollapsingHeader(L.T("Detalhes do plugin") + "###aboutDetails"))
        {
            CenteredText(L.T("Plugin independente para Dalamud. Versão experimental {0}.", Version), 560 * scale);
            CenteredText(L.T("O ChocoboPilot pilota pelo próprio controle de corrida do jogo: nada de teclas simuladas, e a janela do jogo nunca é puxada para a frente. Itens e habilidades passam pela mesma checagem que o jogo faz quando você aperta o botão."), 560 * scale);
            CenteredText(L.T("Nada começa sozinho: carregar o plugin, logar ou entrar numa pista não inicia nada. Só o botão Iniciar (ou /chocobopilot start) começa, e Parar, o rank alvo ou o limite de corridas encerram."), 560 * scale);
            CenteredText(L.T("Compilação e testes locais não substituem a validação dentro do jogo."), 560 * scale);
            CenteredText("/chocobopilot   /chocobopilot start   /chocobopilot stop   /chocobopilot status", 560 * scale);
        }
    }

    // ---- shared look (same building blocks as FatePilot) ----

    private static void PushTheme()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(10, 8) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(9, 5) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 8f * scale);
        var t = theme;
        ImGui.PushStyleColor(ImGuiCol.WindowBg, t.Window);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, t.Child);
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(.91f, .91f, .89f, 1));
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, new Vector4(.59f, .64f, .71f, 1));
        ImGui.PushStyleColor(ImGuiCol.Border, t.Border);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, t.Frame);
        ImGui.PushStyleColor(ImGuiCol.Button, t.Button);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, t.ButtonHovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, t.ButtonActive);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, t.Accent);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, t.Accent);
        ImGui.PushStyleColor(ImGuiCol.Header, t.Header);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, t.HeaderHovered);
        ImGui.PushStyleColor(ImGuiCol.Tab, t.Tab);
        ImGui.PushStyleColor(ImGuiCol.TabHovered, t.TabHovered);
        ImGui.PushStyleColor(ImGuiCol.TabActive, t.TabActive);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, t.TitleBg);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, t.TitleActive);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, t.AccentBright);
        ImGui.PushStyleColor(ImGuiCol.Separator, t.Border);
    }

    private static readonly Vector4 Success = new(.36f, .82f, .58f, 1);
    private static readonly Vector4 Danger = new(.95f, .45f, .38f, 1);
    private static readonly Vector4 Muted = new(.65f, .70f, .77f, 1);
    private const float CardPadding = 14f;

    private static void CenterNext(float width) => ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - width) / 2));

    private static void CenteredText(string text, float maximumWidth)
    {
        var width = Math.Min(ImGui.GetContentRegionAvail().X, maximumWidth);
        var measured = ImGui.CalcTextSize(text, false, width);
        CenterNext(Math.Min(width, measured.X));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    private static void NavSection(string label)
    {
        ImGui.Dummy(new Vector2(0, 6 * ImGuiHelpers.GlobalScale));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 11 * ImGuiHelpers.GlobalScale);
        ImGui.PushStyleColor(ImGuiCol.Text, Muted with { W = .7f });
        ImGui.TextUnformatted(label);
        ImGui.PopStyleColor();
    }

    private void NavItem(Page target, FontAwesomeIcon icon, string label)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var selected = page == target;
        if (ImGui.Selectable("###nav" + target, selected, ImGuiSelectableFlags.None, new Vector2(width, 32 * scale))) page = target;
        var after = ImGui.GetCursorScreenPos();
        if (selected) ImGui.GetWindowDrawList().AddRectFilled(origin, origin + new Vector2(3 * scale, 32 * scale), U32(Gold));
        ImGui.SetCursorScreenPos(origin + new Vector2(11, 7) * scale);
        ImGui.PushStyleColor(ImGuiCol.Text, selected ? Gold : new Vector4(.63f, .68f, .75f, 1));
        DrawSymbol(icon);
        ImGui.PopStyleColor();
        ImGui.SameLine(); ImGui.TextUnformatted(label);
        ImGui.SetCursorScreenPos(after);
    }

    private static void DrawSymbol(FontAwesomeIcon icon)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.TextUnformatted(icon.ToIconString());
        ImGui.PopFont();
    }

    private static void Chip(string text, Vector4 color)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var padding = new Vector2(7, 2) * scale;
        var size = ImGui.CalcTextSize(text) + padding * 2;
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, U32(color with { W = .16f }), size.Y / 2);
        draw.AddRect(origin, origin + size, U32(color with { W = .55f }), size.Y / 2);
        draw.AddText(origin + padding, U32(color), text);
        ImGui.Dummy(size);
    }

    private static void PushPrimaryButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button, theme.Primary);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, theme.PrimaryHovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, theme.PrimaryActive);
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(.08f, .07f, .06f, 1));
    }

    private static void CardTitle(FontAwesomeIcon icon, string title)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Gold);
        DrawSymbol(icon); ImGui.SameLine(); ImGui.TextUnformatted(title);
        ImGui.PopStyleColor();
        ImGui.Dummy(new Vector2(0, 2 * ImGuiHelpers.GlobalScale));
    }

    private static void EmptyState(FontAwesomeIcon icon, string text)
    {
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, Muted with { W = .8f });
        var width = ImGui.CalcTextSize(text).X + ImGui.GetTextLineHeight() + ImGui.GetStyle().ItemSpacing.X;
        CenterNext(Math.Min(width, ImGui.GetContentRegionAvail().X));
        DrawSymbol(icon); ImGui.SameLine(); ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
        ImGui.Spacing();
    }

    private static void PageTitle(string title, string subtitle)
    {
        ImGui.TextColored(Gold, title);
        ImGui.TextWrapped(subtitle);
        ImGui.Spacing();
    }

    private static float CardWidth() =>
        Math.Max(1, ImGui.GetContentRegionAvail().X - (cards.Count > 0 ? CardPadding * ImGuiHelpers.GlobalScale : 0));

    private static void BeginCard(string id)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var pad = CardPadding * ImGuiHelpers.GlobalScale;
        cards.Push((ImGui.GetCursorScreenPos(), width));
        ImGui.PushID(id); ImGui.BeginGroup();
        ImGui.Dummy(new Vector2(width, pad - ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Indent(pad); ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - pad);
    }

    private static void EndCard()
    {
        var pad = CardPadding * ImGuiHelpers.GlobalScale;
        ImGui.PopTextWrapPos(); ImGui.EndGroup(); ImGui.Unindent(pad);
        ImGui.Dummy(new Vector2(0, pad - ImGui.GetStyle().ItemSpacing.Y)); ImGui.EndGroup();
        var card = cards.Pop();
        ImGui.GetWindowDrawList().AddRect(card.Origin, new Vector2(card.Origin.X + card.Width, ImGui.GetItemRectMax().Y),
            ImGui.GetColorU32(ImGuiCol.Border), 8 * ImGuiHelpers.GlobalScale);
        ImGui.PopID(); ImGui.Spacing();
    }

    private static void Help(string text)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip(); ImGui.PushTextWrapPos(420 * ImGuiHelpers.GlobalScale);
            ImGui.TextUnformatted(text); ImGui.PopTextWrapPos(); ImGui.EndTooltip();
        }
    }

    // A labelled bar: fraction filled in the colour, optional tick (e.g. the stamina reserve).
    private static void Meter(string label, float fraction, Vector4 color, string value, float? tick = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextUnformatted(label);
        ImGui.SameLine(130 * scale);
        var width = Math.Max(80 * scale, ImGui.GetContentRegionAvail().X - 80 * scale);
        var height = 12 * scale;
        var origin = ImGui.GetCursorScreenPos() + new Vector2(0, (ImGui.GetTextLineHeight() - height) / 2);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + new Vector2(width, height), U32(theme.Frame), height / 2);
        draw.AddRectFilled(origin, origin + new Vector2(width * Math.Clamp(fraction, 0, 1), height), U32(color), height / 2);
        if (tick is { } t)
        {
            var x = origin.X + width * Math.Clamp(t, 0, 1);
            draw.AddLine(new Vector2(x, origin.Y - 3 * scale), new Vector2(x, origin.Y + height + 3 * scale), U32(new Vector4(1, 1, 1, .85f)), 2 * scale);
        }
        ImGui.Dummy(new Vector2(width, ImGui.GetTextLineHeight()));
        ImGui.SameLine(); ImGui.TextUnformatted(value);
    }
}
