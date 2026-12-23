using System.Drawing;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;

namespace AzerothAICompanion.Tests;

public sealed class MarkdownViewTests
{
    [Fact]
    public void NativeMarkdownFormatsBoldHeadingsListsAndLiteralCodeWithoutNavigating()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                using var box=new RichTextBox {Font=new Font("Segoe UI",10),DetectUrls=false};
                MarkdownView.Set(box,"## Next stop\n- **Ironforge**: train.\n1. Bring `Copper Bar`.\n[Source](https://example.org)");
                Assert.Equal("Next stop\n• Ironforge: train.\n1. Bring Copper Bar.\nSource",box.Text);
                box.Select(0,9); Assert.True(box.SelectionFont!.Bold);
                box.Select(box.Text.IndexOf("Ironforge",StringComparison.Ordinal),9); Assert.True(box.SelectionFont!.Bold);
                box.Select(box.Text.IndexOf("Copper",StringComparison.Ordinal),10); Assert.Equal("Consolas",box.SelectionFont!.FontFamily.Name);
                MarkdownView.Set(box,"No current action."); Assert.Equal("No current action.",box.Text);
            }
            catch(Exception error) {failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
}
