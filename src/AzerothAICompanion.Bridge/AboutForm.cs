using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class AboutForm : Form
{
    internal bool UpdatesRequested { get; private set; }
    internal AboutForm(Action<string>? openBrowser = null, Func<CharacterState?>? selectedCharacter = null,
        SqliteLlmDebugStore? history = null)
    {
        Text = "About AzerothAICompanion";
        Size = new(760, 760);
        MinimumSize = new(580, 450);
        StartPosition = FormStartPosition.CenterParent;
        var content = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new(20), FlowDirection = FlowDirection.TopDown,
            WrapContents = false, AutoScroll = true, AutoScrollMargin = new(0, 52)
        };
        Controls.Add(content);

        void Paragraph(string text, bool heading = false)
        {
            content.Controls.Add(new Label
            {
                Text = text, AutoSize = true, MaximumSize = new(680, 0),
                Margin = new(3, heading ? 16 : 6, 3, 6),
                Font = new Font("Segoe UI", heading ? 11 : 9, heading ? FontStyle.Bold : FontStyle.Regular)
            });
        }
        void Link(string text, string url)
        {
            var link = new LinkLabel { Text = text, AutoSize = true, MaximumSize = new(680, 0) };
            link.LinkClicked += (_, _) => HelpLinks.Open(this, url, openBrowser);
            content.Controls.Add(link);
        }
        void Notice(string title, string resource)
        {
            var button = new Button { Text = title, AutoSize = true, Margin = new(3, 8, 3, 3) };
            button.Click += async (_, _) =>
            {
                using var dialog = new Form { Text = title, Size = new(850, 650), StartPosition = FormStartPosition.CenterParent };
                dialog.Controls.Add(new TextBox
                {
                    Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Both, WordWrap = false, Text = ReadNotice(resource)
                });
                WowTheme.Apply(dialog);
                await dialog.ShowInsideAsync(this);
            };
            content.Controls.Add(button);
        }

        Paragraph("AzerothAICompanion " + Application.ProductVersion.Split('+')[0], true);
        Paragraph("Your journey. Your goals. Your AI companion.");
        Link("Support Zaleo80 on GitHub Sponsors", HelpLinks.Sponsors);
        Paragraph(IntelligenceClient.Available
            ? "This package includes Intelligence.exe, a separate proprietary AI engine."
            : "Local-only build. AI requests are unavailable because this package has no intelligence engine.");
        var updates=new Button {Name="OpenComponentUpdates",Text="External updates…",AutoSize=true,Margin=new(3,8,3,8)};
        updates.Click+=(_,_)=>{UpdatesRequested=true;Close();};content.Controls.Add(updates);
        var support = new Button { Name = "OpenSupportReport", Text = "Anonymous support report…", AutoSize = true };
        support.Click += async (_, _) =>
        {
            using var report = new SupportReportForm(selectedCharacter?.Invoke(), openBrowser, history: history);
            await report.ShowInsideAsync(this);
        };
        content.Controls.Add(support);
        Paragraph("Game observations and reference sources", true);
        Paragraph("Blizzard Entertainment — World of Warcraft, original map artwork and supported in-game APIs, including C_QuestLog for quest objectives and progress.");
        Link("Blizzard Entertainment — World of Warcraft", "https://worldofwarcraft.blizzard.com/");
        Paragraph("Wowhead — direct public item tooltip metadata lookups, quest/item reference links and cited travel reference facts.");
        Link("Retail terrain · Blizzard Entertainment / Wago Tools", "https://wago.tools/db2/Map?build=12.1.7.71586");
        Link("Optional Retail gathering, fishing and vendors · MatFinder", RetailMaterials.Source);
        Link("Wowhead — Retail references", "https://www.wowhead.com/");
        Link("Retail flight and instance artwork © Blizzard Entertainment · Wago Tools and Wowhead", "https://wago.tools/db2/UiMapArtTile?build=12.1.7.71586");
        Paragraph("Retail reference tables · Wago Tools, build 12.1.7.71586. Mapzeroth Modern endpoints and travel links © 2026 tr0tsky, MIT license. Map availability depends on the selected game.");
        Link("Mapzeroth — Modern travel data", RetailAtlas.Project);
        Link("Wowhead — Forever references", "https://www.wowhead.com/forever");
        Paragraph("Thank you to Cillian Berragan and the Shortest Path Forever contributors for their navigation network data!");
        Link("Shortest Path Forever — project and source", "https://github.com/cjber/shortest-path-forever");
        Paragraph("General map and flight reference datasets are provided by the following publishers. Individual research citations remain with their findings and reference data.");
        Link("Undying — maps and points of interest", "https://undying.app/zones");
        Link("Wago Tools — client map tables", "https://wago.tools/db2/UiMap/csv?build=1.60.1.71139");
        Link("Efficient Games — supplementary map artwork", "https://efficient.games/wowf/world-map");
        Link("Forever Quest Log — flight catalogue", "https://foreverquestlog.com/flight-paths/");
        Link("Forever WoW Map — flight coordinates", "https://foreverwowmap.com/flight-paths/");
        Link("Exehn — Forever Dungeon Journal maps and boss positions", "https://foreverjournal.pro/about");
        Link("Forever WoW Map — dated raid and Blackrock Spire floor references", "https://foreverwowmap.com/");

        Paragraph("AI, software and artwork", true);
        Paragraph("OpenAI — ChatGPT subscription connection through the bundled official Codex helper. Microsoft Bing — browser search shortcut when no specific reference is available. AI research sources are credited with each result.");
        Link("OpenAI Codex — official helper source", "https://github.com/openai/codex/releases/tag/rust-v0.172.0");
        Link("Microsoft Bing", "https://www.bing.com/");
        Paragraph("Microsoft .NET / Windows Forms and Microsoft.Data.Sqlite; SQLite / SQLitePCLRaw; rxi/json.lua; Caudex by Hjort Nidudsson and Metamorphous by Sorkin Type Co (SIL OFL 1.1); Twemoji by Twitter and contributors (CC BY 4.0); Unicode emoji data (Unicode License V3). Parchment and app icon artwork were generated for this project with OpenAI image generation.");
        Paragraph("Downloadable starting terrain: Forever 1.60.1, build 71139.\nShortest Path Forever data and this application: GPL-3.0-or-later.\nOther bundled components retain their own licenses.\nCorresponding source and reconstruction scripts accompany the portable release.");
        Notice("All third-party credits and notices", "Credits.THIRD-PARTY-NOTICES.md");
        Notice("Map image decoder license", "ImageCodec.LICENSE.txt");
        Notice("Map image decoder third-party notices", "ImageCodec.THIRD-PARTY-NOTICES.txt");
        Notice("GNU GPL license", "LocalNavigation.LICENSE");
        Notice("Navigation data notices", "LocalNavigation.THIRD_PARTY.md");

        content.Controls.Add(new Panel { Size = new(1, 42), Margin = Padding.Empty, TabStop = false });

        void WrapContent()
        {
            var width = Math.Max(200, content.ClientSize.Width - content.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 12);
            foreach (Control control in content.Controls)
                if (control is Label) control.MaximumSize = new(width, 0);
        }
        content.SizeChanged += (_, _) => WrapContent();
        WrapContent();
        WowTheme.Apply(this);
    }

    internal static string ReadNotice(string resource)
    {
        using var stream = typeof(AboutForm).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded notice: " + resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
