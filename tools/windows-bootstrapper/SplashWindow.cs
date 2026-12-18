using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Ryzon.Bootstrapper;

/// <summary>The Mica install splash (layout from RyzonSplash.cs). Shown only while the client downloads; its bar follows the real download progress.</summary>
public sealed class SplashWindow : Window
{
    // Outlines traced from the supplied Ryzon artwork.
    const string Mark = "F0 M154,86 L415,155 345,415 85,345 Z M222,167 L278,182 274,198 Q293,184 326,191 L312,244 Q272,224 261,260 L243,326 184,311 Z";

    readonly CancellationTokenSource cts = new();
    readonly TaskCompletionSource<bool> completed = new();
    public Task<bool> Completed => completed.Task;
    readonly Border fill, track;
    double target, shown;

    public SplashWindow()
    {
        Title = "Ryzon"; Width = 560; Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent; UseLayoutRounding = true;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/ryzon.ico"));
        // GlassFrameThickness -1 keeps WPF from resetting the DWM frame extension that Mica needs.
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(-1), CornerRadius = new CornerRadius(0) });

        var root = new Grid { Background = Brushes.Transparent };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(74) });
        Content = root;

        var hero = new Border { Background = Brushes.Transparent, Child = Logo(Mark, 221, 221) };
        hero.MouseLeftButtonDown += delegate { DragMove(); };
        root.Children.Add(hero);

        fill = new Border { Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        track = new Border { Background = Brush(255, 255, 255, 38), Child = fill };
        Grid.SetRow(track, 1); root.Children.Add(track);

        var footer = new DockPanel { Margin = new Thickness(26, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center, LastChildFill = false };
        Grid.SetRow(footer, 2); root.Children.Add(footer);
        var wordmark = LoadWordmark();
        DockPanel.SetDock(wordmark, Dock.Left); footer.Children.Add(wordmark);

        var cancel = new Button
        {
            Content = "Cancel", Width = 92, Height = 34, FontSize = 13, Foreground = Brushes.White,
            Background = Brush(255, 255, 255, 24), BorderBrush = Brush(255, 255, 255, 48), Cursor = Cursors.Hand
        };
        cancel.Click += delegate { Cancel(); };
        DockPanel.SetDock(cancel, Dock.Right); footer.Children.Add(cancel);

        PreviewKeyDown += (_, a) => { if (a.Key == Key.Escape) { a.Handled = true; Cancel(); } };
        SourceInitialized += delegate { if (!Mica.Apply(this)) root.Background = Brush(32, 35, 43, 255); };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += delegate
        {
            shown += (target - shown) * 0.12;           // ease toward the real progress
            fill.Width = track.ActualWidth * Math.Clamp(shown, 0, 1);
        };
        ContentRendered += async delegate { Mica.Apply(this); timer.Start(); await Run(); };
        Closed += delegate { timer.Stop(); };
    }

    void Cancel() { cts.Cancel(); completed.TrySetResult(false); Close(); }

    async Task Run()
    {
        try
        {
            await Installer.EnsureInstalled((f, _, _) => Dispatcher.Invoke(() => target = Math.Max(target, f)), cts.Token);
            target = 1;
            await Task.Delay(500);
            completed.TrySetResult(true); Close();
        }
        catch (OperationCanceledException) { completed.TrySetResult(false); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Couldn't install Ryzon: " + ex.Message, "Ryzon", MessageBoxButton.OK, MessageBoxImage.Warning);
            completed.TrySetResult(false); Close();
        }
    }

    static Viewbox LoadWordmark()
    {
        var svg = new System.Xml.XmlDocument { XmlResolver = null };
        using (var stream = typeof(SplashWindow).Assembly.GetManifestResourceStream("Wordmark.svg")!) svg.Load(stream);
        var canvas = new Canvas { Width = 1280, Height = 299 };
        foreach (System.Xml.XmlElement e in svg.DocumentElement!.GetElementsByTagName("path"))
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("F1 " + e.GetAttribute("d")),
                Fill = (System.Windows.Media.Brush)new BrushConverter().ConvertFromInvariantString(e.GetAttribute("fill"))!
            });
        return new Viewbox { Width = 108, Height = 26, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, Child = canvas };
    }

    static System.Windows.Shapes.Path Logo(string outline, double w, double h) => new()
    {
        Data = Geometry.Parse(outline), Fill = Brushes.White, Stretch = Stretch.Uniform, Width = w, Height = h,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    static SolidColorBrush Brush(byte r, byte g, byte b, byte a) => new(Color.FromArgb(a, r, g, b));
}
