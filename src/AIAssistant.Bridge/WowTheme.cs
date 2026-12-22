using System.Runtime.CompilerServices;

namespace AIAssistant.Bridge;

internal static class WowTheme
{
    internal static readonly Color Background = Color.FromArgb(24, 26, 29);
    internal static readonly Color Surface = Color.FromArgb(40, 35, 29);
    internal static readonly Color Gold = Color.FromArgb(215, 179, 103);
    internal static readonly Color Text = Color.FromArgb(239, 224, 193);
    internal static readonly Color Warning = Color.FromArgb(255, 188, 94);
    private static readonly Color Bronze = Color.FromArgb(122, 94, 52);
    private static readonly Color Paper = Color.FromArgb(233, 218, 180);
    private static readonly Color Ink = Color.FromArgb(47, 36, 23);
    private static readonly ConditionalWeakTable<Control, object> attached = new();

    internal static void Apply(Control root)
    {
        // Embedded dialogs already have their own final styling, including the primary action.
        if (root is MapCanvas or DialogCard or DialogShade) return;
        root.BackColor = root is Form ? Background : Surface; root.ForeColor = Text;
        switch (root)
        {
            case WowTextScrollPanel or QuestScrollBar or TitleUpdateSpinner:
                root.BackColor = Color.Transparent; break;
            case QuestBriefingPage page:
                page.BackColor = Paper; break;
            case Label { Name: "AdviceStatus", Parent: QuestBriefingPage }:
            case QuestBriefingActions:
                root.BackColor = Color.Transparent; root.ForeColor = Ink; break;
            case MenuStrip menu:
                var renderer = new ToolStripProfessionalRenderer(new MenuColors());
                menu.Renderer = renderer;
                void StyleItems(ToolStripItemCollection items)
                {
                    foreach (ToolStripItem item in items)
                    {
                        item.ForeColor = Text; item.BackColor = Surface;
                        if (item is ToolStripControlHost host) Apply(host.Control);
                        if (item is ToolStripMenuItem entry)
                        { entry.DropDown.Renderer = renderer; entry.DropDown.BackColor = Surface; StyleItems(entry.DropDownItems); }
                    }
                }
                StyleItems(menu.Items); break;
            case Button button:
                button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Bronze;
                button.FlatAppearance.MouseOverBackColor = Color.FromArgb(89, 45, 28);
                button.FlatAppearance.MouseDownBackColor = Color.FromArgb(105, 38, 24);
                button.BackColor = Color.FromArgb(65, 36, 27); button.ForeColor = Text;
                button.Font = new Font("Segoe UI", 9, FontStyle.Bold); break;
            case RichTextBox rich:
                rich.BackColor = rich.ReadOnly ? Paper : Background; rich.ForeColor = rich.ReadOnly ? Ink : Text;
                rich.BorderStyle = BorderStyle.None; break;
            case Label { Name: "ClearMapSearch" }:
                root.BackColor = Color.FromArgb(22, 23, 25);
                root.ForeColor = Gold;
                break;
            case TextBox box:
                box.BackColor = box.ReadOnly ? Paper : Color.FromArgb(22, 23, 25);
                box.ForeColor = box.ReadOnly ? Ink : Text; break;
            case ComboBox combo:
                combo.BackColor = Color.FromArgb(27, 28, 30); combo.ForeColor = Text; combo.FlatStyle = FlatStyle.Flat; break;
            case DataGridView grid:
                grid.BackgroundColor = Background; grid.GridColor = Bronze; grid.EnableHeadersVisualStyles = false;
                grid.ColumnHeadersDefaultCellStyle.BackColor = Surface; grid.ColumnHeadersDefaultCellStyle.ForeColor = Gold;
                grid.DefaultCellStyle.BackColor = Background; grid.DefaultCellStyle.ForeColor = Text;
                grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(89, 45, 28); grid.DefaultCellStyle.SelectionForeColor = Text; break;
            case GroupBox group:
                group.ForeColor = Gold; group.Font = new Font("Georgia", 10, FontStyle.Bold); break;
            case LinkLabel link:
                link.LinkColor = Gold; link.ActiveLinkColor = Text; link.VisitedLinkColor = Gold; break;
            case SplitContainer split:
                split.BackColor = Bronze; split.Panel1.BackColor = Background; split.Panel2.BackColor = Surface; break;
            case TabPage tab:
                tab.UseVisualStyleBackColor = false; break;
        }
        if (root.Parent is QuestBriefingActions || root.Parent?.Parent is QuestBriefingActions)
        {
            if (root is not Button) { root.BackColor = Color.Transparent; root.ForeColor = Ink; }
            if (root is LinkLabel paperSource)
            { paperSource.LinkColor = Ink; paperSource.ActiveLinkColor = Color.FromArgb(115, 65, 20); paperSource.VisitedLinkColor = Ink; }
        }
        if (ChatSurface.IsChatControl(root))
        {
            if (root is not Button)
            {
                root.BackColor = ChatSurface.Background;
                root.ForeColor = root is Label ? ChatSurface.Muted : ChatSurface.Foreground;
            }
            if (root is Label { Name: "ChatChannel" } or ChatComposerTextBox) root.ForeColor = ChatSurface.PlayerMessage;
        }
        if (!attached.TryGetValue(root, out _))
        {
            attached.Add(root, new());
            root.ControlAdded += (_, e) => { if (e.Control is not null) Apply(e.Control); };
            if (root is Form form)
            {
                form.Icon = ApplicationArtwork.Icon;
                var frame = new WowWindowFrame(form);
                form.HandleCreated += (_, _) => frame.Attach();
                if (form.IsHandleCreated) frame.Attach();
            }
        }
        foreach (Control child in root.Controls) Apply(child);
    }
    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuItemSelected => Color.FromArgb(89, 45, 28);
        public override Color MenuItemSelectedGradientBegin => MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd => MenuItemSelected;
        public override Color MenuItemPressedGradientBegin => MenuItemSelected;
        public override Color MenuItemPressedGradientEnd => MenuItemSelected;
        public override Color MenuBorder => Gold;
        public override Color MenuItemBorder => Gold;
        public override Color CheckBackground => Bronze;
        public override Color CheckSelectedBackground => Bronze;
    }
}

