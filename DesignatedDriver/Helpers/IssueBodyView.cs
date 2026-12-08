using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Helpers;

/// <summary>
/// An issue's body or comment as WPF, from <see cref="IssueBodyLayout"/>'s blocks (issue 89): headings bolder, lists and
/// task lines indented with their marks, code in a box, No response greyed. Shared by Start work's issue card and the
/// Triage screen (issues 111 and 112), so both read an issue the same way.
/// </summary>
public static class IssueBodyView
{
    /// <summary>The body's blocks as elements, in order; empty when the body has nothing to show.</summary>
    public static IEnumerable<FrameworkElement> Elements(string body) => IssueBodyLayout.Parse(body).Select(Element);

    /// <summary>
    /// One comment: a line with its author and date, then its body laid out as an issue's is. The whole carries an
    /// accessible name with the author and date (issue 111).
    /// </summary>
    public static FrameworkElement Comment(GhIssueComment comment)
    {
        var author = comment.Author?.Login is { Length: > 0 } login ? login : Strings.Comment_UnknownAuthor;
        var heading = string.Format(Strings.Comment_Heading, author, Date(comment.CreatedAt));
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        panel.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush("TextSecondaryBrush"), Margin = new Thickness(0, 0, 0, 4) });
        foreach (var element in Elements(comment.Body)) panel.Children.Add(element);
        AutomationProperties.SetName(panel, heading);
        return new Border { BorderBrush = UiHelpers.Brush("BorderLightBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = panel, Margin = new Thickness(0, 8, 0, 0) };
    }

    /// <summary>A date as the card shows it: 3 December 2026, in local time; empty when unknown.</summary>
    public static string Date(DateTime when)
        => when == default ? "" : when.ToLocalTime().ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    /// <summary>A date and time as Review's activity since a review shows them: 3 December 2026, 16:05, in local time; empty when unknown.</summary>
    public static string DateAndTime(DateTime when)
        => when == default ? "" : when.ToLocalTime().ToString("d MMMM yyyy, HH:mm", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    /// <summary>One block of the body as WPF: headings bolder, lists and task lines indented with their marks, code in a box, No response greyed.</summary>
    public static FrameworkElement Element(BodyBlock block)
    {
        switch (block.Kind)
        {
            case BodyBlockKind.Heading:
                var heading = SpanText(block.Spans);
                heading.FontWeight = FontWeights.SemiBold;
                heading.FontSize = block.Level <= 2 ? 17 : 15;
                heading.Margin = new Thickness(0, 10, 0, 4);
                return heading;
            case BodyBlockKind.NoResponse:
                var none = SpanText(block.Spans);
                none.FontStyle = FontStyles.Italic;
                none.Foreground = UiHelpers.Brush("TextTertiaryBrush");
                none.Margin = new Thickness(0, 0, 0, 6);
                return none;
            case BodyBlockKind.Code:
                return new Border
                {
                    Background = UiHelpers.Brush("NeutralSoftestBrush"),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 6),
                    Child = new TextBlock { Text = block.Text, FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap },
                };
            case BodyBlockKind.Bullet:
            case BodyBlockKind.Task:
                var row = new Grid { Margin = new Thickness(block.Level * 18, 0, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var mark = block.Kind == BodyBlockKind.Task ? (block.Ticked ? "☑" : "☐") : block.Marker.Length > 0 ? block.Marker : "•";
                row.Children.Add(new TextBlock { Text = mark, FontFamily = new System.Windows.Media.FontFamily("Segoe UI Symbol, Segoe UI"), Foreground = UiHelpers.Brush("TextSecondaryBrush") });
                var text = SpanText(block.Spans);
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                AutomationProperties.SetName(row, block.Kind != BodyBlockKind.Task ? block.Text
                    : string.Format(block.Ticked ? Strings.StartWork_Ticked : Strings.StartWork_NotTicked, block.Text));
                return row;
            default:
                var paragraph = SpanText(block.Spans);
                paragraph.Margin = new Thickness(0, 0, 0, 6);
                return paragraph;
        }
    }

    /// <summary>A wrapping text block of the spans, bold and code runs marked.</summary>
    private static TextBlock SpanText(IReadOnlyList<BodySpan> spans)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiHelpers.Brush("TextPrimaryBrush") };
        foreach (var span in spans)
        {
            var run = new System.Windows.Documents.Run(span.Text);
            if (span.Bold) run.FontWeight = FontWeights.SemiBold;
            if (span.Code)
            {
                run.FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas");
                run.Background = UiHelpers.Brush("NeutralSoftestBrush");
            }
            text.Inlines.Add(run);
        }
        return text;
    }
}
