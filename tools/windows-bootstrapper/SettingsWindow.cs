using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ryzon.Bootstrapper;

/// <summary>Opened only with --settings (Start menu "Ryzon Settings"); the normal entry points go straight to the splash.</summary>
public sealed class SettingsWindow : Window
{
    public SettingsWindow()
    {
        Title = "Ryzon Settings"; Width = 420; Height = 260; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x1B, 0x1B, 0x1D));
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/ryzon.ico"));
        SourceInitialized += delegate { Mica.Apply(this); };

        var repair = new Button { Content = "Repair / reinstall client", Style = (Style)Application.Current.Resources["SecondaryButton"], Margin = new Thickness(0, 22, 0, 0) };
        var note = new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), FontSize = 12, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        repair.Click += async delegate
        {
            repair.IsEnabled = false; note.Text = "Reinstalling…";
            try { await Installer.Refresh(CancellationToken.None); await Installer.EnsureInstalled((f, t, d) => Dispatcher.Invoke(() => note.Text = d.Length > 0 ? d : t), CancellationToken.None, true); Installer.SelfInstall(); note.Text = "Done."; }
            catch (Exception ex) { note.Text = ex.Message; }
            repair.IsEnabled = true;
        };

        var panel = new StackPanel { Margin = new Thickness(28, 28, 28, 20) };
        panel.Children.Add(new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/wordmark.png")), Height = 24, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 24) });
        panel.Children.Add(repair); panel.Children.Add(note);
        Content = panel;
    }
}
