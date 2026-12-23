using System.Drawing;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

// Test-only host for the production renderer. The application opens one MapForm.
internal sealed class AdviceForm : Form
{
    private readonly AdviceView view;
    internal AdviceForm(Func<(Receipt? Recommendation, string Status)> read)
    {
        MinimumSize = new Size(1000, 700); Size = new Size(1280, 900);
        view = new(read);
        Controls.Add(view); WowTheme.Apply(this);
    }
    internal void ShowRecommendation(Receipt receipt) => view.ShowRecommendation(receipt);
}
