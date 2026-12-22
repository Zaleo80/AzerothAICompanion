using System.Windows.Forms;
using AIAssistant.Bridge;

namespace AIAssistant.Tests;

internal static class ViewMenuTestsSupport
{
    internal static ToolStripMenuItem ViewItem(this MapForm form, params string[] path)
    {
        var item = form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "View");
        foreach (var name in path)
            item = item.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == name);
        return item;
    }

    internal static Form PoiWindow(this MapForm form) =>
        Assert.Single(form.Dialogs(), window => window.Name == "PoiDialog");
}
