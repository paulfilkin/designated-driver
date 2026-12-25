using System.Windows;
using DesignatedDriver.Helpers;

namespace DesignatedDriver.Windows;

/// <summary>Shows a block of text, such as a diff, in a monospaced box.</summary>
public partial class TextWindow : Window
{
    public TextWindow(string title, string heading, string body)
    {
        InitializeComponent();
        Title = title;
        HeadingText.Text = heading;
        BodyText.Text = body;

        // Read before the window has a handle: WPF can change them for the scale of the monitor the app was started from (issue 256).
        double width = Width, height = Height;
        SourceInitialized += (_, _) => { if (Owner is { } owner) MonitorHelper.CentreOver(this, owner, width, height); };
    }

    private void Copy_Click(object sender, RoutedEventArgs e) => UiHelpers.CopyToClipboard(BodyText.Text);
}
