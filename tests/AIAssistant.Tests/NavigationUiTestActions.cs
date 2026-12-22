using AIAssistant.Bridge;
using System.Windows.Forms;
namespace AIAssistant.Tests;

internal static class NavigationUiTestActions
{
    internal static ToolStripMenuItem Research(AdviceView view)
    {
        var menu=new ToolStripMenuItem("Assistant");view.PopulateActions(menu);
        return menu.DropDownItems.OfType<ToolStripMenuItem>().Single(item=>item.Text=="Research navigation");
    }
}
