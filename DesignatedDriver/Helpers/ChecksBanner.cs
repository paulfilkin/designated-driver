using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Helpers;

/// <summary>What the checks banner shows (issues 117 and 119).</summary>
public enum ChecksBannerState { Hidden, Running, NotStarted, NoneAfterLimit }

/// <summary>
/// The notice Review and Submit show while a pull request's checks run (issue 117), or while the checks the default
/// branch requires haven't started (issue 119): what is happening, a line saying what waits and how often the screen
/// looks again, and a moving progress bar as the busy strip has while there is something to wait for. It says what
/// to announce when it appears or changes for a pull request, and when that pull request's checks finish.
/// </summary>
public sealed class ChecksBanner
{
    private readonly TextBlock _title;
    private readonly TextBlock _detail;
    private readonly ProgressBar _bar;
    private int _number;
    private ChecksBannerState _state;

    public ChecksBanner()
    {
        _title = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        _detail = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        _bar = new ProgressBar { IsIndeterminate = true, Height = 6 };
        AutomationProperties.SetName(_bar, Strings.Checks_Running);
        Element = new Border
        {
            Style = (Style)Application.Current.FindResource("NoticeStyle"),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Children = { _title, _detail, _bar } },
        };
    }

    /// <summary>The notice itself, for the screen to place.</summary>
    public Border Element { get; }

    public bool IsShown => _state != ChecksBannerState.Hidden;

    /// <summary>Shows the banner for running checks, or hides it: the form issue 117 uses.</summary>
    public string Update(int number, bool running, IReadOnlyList<string> names, string detail)
        => Update(number, running ? ChecksBannerState.Running : ChecksBannerState.Hidden, names, detail);

    /// <summary>
    /// Shows the banner in a state for a pull request, or hides it. Returns what to announce: the banner's text when it
    /// appears or moves to another state, that the checks have finished when it goes for the same pull request after
    /// they ran or were awaited, otherwise nothing. Running checks narrowing as they finish announce nothing.
    /// </summary>
    public string Update(int number, ChecksBannerState state, IReadOnlyList<string> names, string detail)
    {
        var before = number == _number ? _state : ChecksBannerState.Hidden;
        _number = number;
        _state = state;
        Element.Visibility = state == ChecksBannerState.Hidden ? Visibility.Collapsed : Visibility.Visible;
        if (state == ChecksBannerState.Hidden)
            return before is ChecksBannerState.Running or ChecksBannerState.NotStarted ? Strings.Checks_Finished : "";
        _title.Text = state switch
        {
            ChecksBannerState.NotStarted => Strings.Checks_NotStarted,
            ChecksBannerState.NoneAfterLimit => string.Format(Strings.Checks_NoneAfterLimit, (int)ReviewRules.NotStartedLimit.TotalMinutes),
            _ => ReviewRules.RunningText(names),
        };
        _detail.Text = detail;
        _bar.Visibility = state == ChecksBannerState.NoneAfterLimit ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(Element, _title.Text + " " + detail);
        return before == state ? "" : _title.Text;
    }
}
