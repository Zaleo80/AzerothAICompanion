using System.Reflection;
using System.Windows.Forms;
using AIAssistant.Bridge;

namespace AIAssistant.Tests;

internal static class ChatInputKeys
{
    internal static void PressEnter(this ChatComposerTextBox input) => input.PressKey(Keys.Enter);

    internal static void PressKey(this ChatComposerTextBox input, Keys keys, bool handled = true)
    {
        var key = new KeyEventArgs(keys);
        typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(input, [key]);
        Assert.Equal(handled, key.SuppressKeyPress);
    }
}
