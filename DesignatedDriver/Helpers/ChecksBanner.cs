using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Helpers;

/// <summary>
/// The notice Review and Submit show while a pull request's checks run (issue 117): the running checks by name, a
/// line saying what waits and how often the screen looks again, and a moving progress bar as the busy strip has.
/// It says what to announce when it appears for a pull request and when that pull request's checks finish.
/// </summary>
public sealed class ChecksBanner
{
    private readonly TextBlock _title;
    private readonly TextBlock _detail;
    private int _number;
    private bool _shown;

    public ChecksBanner()
    {
        _title = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        _detail = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        var bar = new ProgressBar { IsIndeterminate = true, Height = 6 };
        AutomationProperties.SetName(bar, Strings.Checks_Running);
        Element = new Border
        {
            Style = (Style)Application.Current.FindResource("NoticeStyle"),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Children = { _title, _detail, bar } },
        };
    }

    /// <summary>The notice itself, for the screen to place.</summary>
    public Border Element { get; }

    public bool IsShown => _shown;

    /// <summary>
    /// Shows or hides the banner for a pull request. Returns what to announce: the banner's text when it appears, that
    /// the checks have finished when it goes for the same pull request, otherwise nothing.
    /// </summary>
    public string Update(int number, bool running, IReadOnlyList<string> names, string detail)
    {
        bool same = number == _number;
        bool wasShown = _shown && same;
        _number = number;
        _shown = running;
        Element.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (!running) return wasShown ? Strings.Checks_Finished : "";
        _title.Text = ReviewRules.RunningText(names);
        _detail.Text = detail;
        AutomationProperties.SetName(Element, _title.Text + " " + detail);
        return wasShown ? "" : _title.Text;
    }
}
