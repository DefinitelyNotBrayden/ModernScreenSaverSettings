using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenSaverSettings.Views;

/// <summary>A small modern message box (replaces e.g. "This screen saver has no options that you can set").</summary>
public partial class MessageWindow : FluentWindow
{
    public MessageWindow(string heading, string message)
    {
        InitializeComponent();
        HeadingText.Text = heading;
        MessageText.Text = message;
        Loaded += (_, _) => SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: true);
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
