using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Ryzon.Bootstrapper;

/// <summary>Corestrap's Fluent bootstrapper dialog ("Starting Roblox..."), rebuilt for Ryzon: 500x280 Mica, icon, message, progress bar, Cancel.</summary>
public sealed class LaunchWindow : Window
{
    readonly CancellationTokenSource cts = new();
    readonly TextBlock message;
    readonly Button cancel;
    readonly TranslateTransform shift = new();
    Process? launcher; bool launched;

    public LaunchWindow()
    {
        Title = "Ryzon"; Width = 500; Height = 280;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent; UseLayoutRounding = true; SnapsToDevicePixels = true;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/ryzon.ico"));
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(-1), CornerRadius = new CornerRadius(0) });
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];

        var root = new Grid { Margin = new Thickness(32, 16, 32, 16), Background = Brushes.Transparent };
        for (int i = 0; i < 4; i++) root.RowDefinitions.Add(new RowDefinition { Height = i == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };

        var icon = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/mark.png")),
            Width = 80, Height = 80, Margin = new Thickness(0, 30, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top
        };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        root.Children.Add(icon);

        message = new TextBlock { Text = "Starting Ryzon...", FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
        Grid.SetRow(message, 1); root.Children.Add(message);

        // Indeterminate bar (WPF UI style: thin rounded track with a sliding segment)
        var bar = new Border { Width = 140, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = Brushes.White, RenderTransform = shift };
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Margin = new Thickness(0, 4, 0, 20), ClipToBounds = true, Child = bar };
        Grid.SetRow(track, 2); root.Children.Add(track);
        track.Loaded += (_, _) => shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-140, track.ActualWidth, TimeSpan.FromSeconds(1.5)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });

        cancel = new Button { Content = "Cancel", Width = 120, FontSize = 14, Padding = new Thickness(4, 6, 4, 6), HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)Application.Current.Resources["SecondaryButton"] };
        cancel.Click += delegate { Cancel(); };
        Grid.SetRow(cancel, 3); root.Children.Add(cancel);
        Content = root;

        PreviewKeyDown += (_, a) => { if (a.Key == Key.Escape) { a.Handled = true; Cancel(); } };
        SourceInitialized += delegate { if (!Mica.Apply(this)) Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)); };
        ContentRendered += async delegate { Mica.Apply(this); await Run(); };
    }

    void Cancel()
    {
        cts.Cancel();
        if (launcher is { } l && !launched) try { l.Kill(); } catch { }
        Environment.Exit(0);
    }

    async Task Run()
    {
        try
        {
            // The Play link (ryzonx-player:...) goes to the launcher as is; from the Start menu there is none and the app opens.
            var link = App.Args.FirstOrDefault(a => a.StartsWith(Installer.Scheme, StringComparison.OrdinalIgnoreCase) || a.StartsWith("roblox", StringComparison.OrdinalIgnoreCase)) ?? "";
            try { Installer.SelfInstall(); } catch (Exception e) { Patcher.Log("self-install: " + e.Message); }
            Branding.Apply();   // no-op once the installed client is already rebranded
            if (!Installer.IsInstalled) { Fail("Ryzon isn't installed. Open Ryzon Settings and use Repair."); return; }

            launcher = Patcher.StartLauncher(link);
            if (launcher is null) { Fail("Couldn't start Ryzon. Please try again."); return; }
            message.Text = "Connecting to Ryzon...";
            var up = await Patcher.WaitForPlayer(launcher, TimeSpan.FromSeconds(90), cts.Token);
            if (cts.IsCancellationRequested) return;
            if (!up) { Fail("Couldn't start Ryzon. Please try again."); return; }

            launched = true;
            message.Text = "Ryzon is ready";
            await Task.Delay(800);
            Environment.Exit(0);
        }
        catch (Exception ex) { Patcher.Log("launch failed: " + ex); Fail(ex.Message); }
    }

    void Fail(string text)
    {
        MessageBox.Show(this, text, "Ryzon", MessageBoxButton.OK, MessageBoxImage.Warning);
        Environment.Exit(1);
    }
}
