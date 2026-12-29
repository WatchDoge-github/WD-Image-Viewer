using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("WD Image Viewer")]
[assembly: AssemblyProduct("WD Image Viewer")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var application = new Application();
        application.Run(new ViewerWindow(args.Length == 0 ? null : args[0]));
    }
}

internal sealed class ViewerWindow : Window
{
    private const int WheelStep = 120;
    private readonly PictureView picture = new PictureView();
    private readonly TextBlock resolution = new TextBlock
    {
        Margin = new Thickness(0, 0, 14, 0),
        Foreground = new SolidColorBrush(Color.FromRgb(196, 203, 215)),
        VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "ПКМ + колесо — масштаб у курсора. Двойной щелчок ПКМ — заполнить экран.\n" +
            "Двойной щелчок ЛКМ — 1:1. Удерживайте ЛКМ для перемещения."
    };
    private readonly DispatcherTimer gifTimer = new DispatcherTimer();
    private GifAnimation animation;
    private readonly TextBlock fileName = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 540 };
    private readonly Border message;
    private readonly Button revealButton;
    private readonly Button deleteButton;
    private readonly Button slideshowButton;
    private readonly Slider slideshowInterval;
    private readonly CheckBox slideshowRepeat;
    private readonly CheckBox shuffleImages;
    private readonly ComboBox sortBy;
    private readonly ComboBox sortDirection;
    private readonly Random random = new Random();
    private readonly DispatcherTimer slideshowTimer = new DispatcherTimer();
    private readonly SlideshowSettings slideshowSettings = new SlideshowSettings();
    private readonly int initialInterval;
    private readonly bool initialRepeat;
    private readonly bool initialShuffle;
    private readonly ImageSort initialSort;
    private readonly bool initialDescending;
    private readonly SemaphoreSlim decoder = new SemaphoreSlim(1);
    private readonly string initialPath;
    private readonly IntPtr launchMonitor = NativeMethods.MonitorFromWindow(NativeMethods.GetForegroundWindow(), 2);

    private CancellationTokenSource imageLoad;
    private CancellationTokenSource browsing;
    private ImageSequence sequence;
    private string currentPath;
    private bool lookingUpFolder;
    private bool deleting;
    private int pendingNavigation;
    private int wheelRemainder;
    private bool slideshowPlaying;
    private int slideshowRun;

    public ViewerWindow(string path)
    {
        initialPath = path;
        Title = "WD Image Viewer";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;

        var layout = new Grid { Background = Brushes.Black };
        layout.Children.Add(picture);
        picture.ScaleChanged += UpdateResolution;
        picture.ZoomChanged += async () =>
        {
            if (picture.NeedsFullSize && imageLoad == null)
                await DisplayAsync(currentPath, true);
            UpdateResolution();
        };
        gifTimer.Tick += AdvanceGif;

        message = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 28, 29, 32)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20, 14, 20, 14),
            Margin = new Thickness(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Child = status
        };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        layout.Children.Add(message);

        var menu = new DockPanel { LastChildFill = true };
        AddButton(menu, "×", "Закрыть (Esc)", Close);
        AddButton(menu, "→", "Следующее изображение (→)", async () => await NavigateAsync(1));
        AddButton(menu, "←", "Предыдущее изображение (←)", async () => await NavigateAsync(-1));
        AddButton(menu, "…", "Открыть файл (Ctrl+O)", OpenFile);
        revealButton = AddButton(menu, "В Проводнике", "Показать файл в Проводнике", RevealCurrentImage, 116, 14);
        deleteButton = AddButton(menu, "Удалить", "Переместить изображение в Корзину", async () => await DeleteCurrentImageAsync(), 76, 14);
        UpdateFileActions();

        int interval = 5;
        bool repeat = false;
        bool shuffleEnabled = false;
        var imageSort = ImageSort.Name;
        bool descending = false;
        try
        {
            interval = slideshowSettings.IntervalSeconds;
            repeat = slideshowSettings.Repeat;
            shuffleEnabled = slideshowSettings.Shuffle;
            imageSort = slideshowSettings.SortBy;
            descending = slideshowSettings.Descending;
        }
        catch (ConfigurationErrorsException) { }

        slideshowInterval = new Slider
        {
            Minimum = 1,
            Maximum = 60,
            Value = interval,
            Width = 104,
            IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true,
            TickFrequency = 1,
            SmallChange = 1,
            LargeChange = 5,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Интервал между изображениями"
        };
        AutomationProperties.SetName(slideshowInterval, "Интервал слайдшоу в секундах");
        slideshowRepeat = new CheckBox
        {
            Content = "Повтор",
            IsChecked = repeat,
            Margin = new Thickness(10, 0, 8, 0),
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "После последнего изображения вернуться к первому"
        };
        initialInterval = (int)slideshowInterval.Value;
        initialRepeat = repeat;
        initialShuffle = shuffleEnabled;
        shuffleImages = new CheckBox
        {
            Content = "Перемешать",
            IsChecked = shuffleEnabled,
            Margin = new Thickness(6, 0, 8, 0),
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Случайный порядок при перелистывании и в слайдшоу"
        };

        var intervalLabel = new TextBlock
        {
            Text = initialInterval + " с",
            MinWidth = 34,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var slideshowOptions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        slideshowOptions.Children.Add(slideshowInterval);
        slideshowOptions.Children.Add(intervalLabel);
        slideshowOptions.Children.Add(slideshowRepeat);
        DockPanel.SetDock(slideshowOptions, Dock.Right);
        menu.Children.Add(slideshowOptions);
        slideshowButton = AddButton(menu, "Слайдшоу", "Запустить слайдшоу", () =>
        {
            if (currentPath != null)
                SetSlideshowPlaying(!slideshowPlaying);
        }, 104, 14);

        initialSort = Enum.IsDefined(typeof(ImageSort), imageSort) ? imageSort : ImageSort.Name;
        initialDescending = descending;
        DockPanel.SetDock(shuffleImages, Dock.Right);
        menu.Children.Add(shuffleImages);
        sortDirection = AddChoice(menu, "Направление сортировки", 128, descending ? 1 : 0,
            "↑ Возрастание", "↓ Убывание");
        sortBy = AddChoice(menu, "Сортировка", 154, (int)initialSort,
            "По имени", "По дате изменения", "По размеру файла", "По формату");
        sortBy.SelectionChanged += (sender, args) => SortChanged();
        sortDirection.SelectionChanged += (sender, args) => SortChanged();
        shuffleImages.Click += (sender, args) => RestartNavigationOrder();

        slideshowTimer.Tick += async (sender, args) =>
        {
            slideshowTimer.Stop();
            await NavigateAsync(0, slideshowRun);
        };
        slideshowInterval.ValueChanged += (sender, args) =>
        {
            intervalLabel.Text = (int)args.NewValue + " с";
            ScheduleNextSlide();
        };

        DockPanel.SetDock(resolution, Dock.Right);
        menu.Children.Add(resolution);
        fileName.Margin = new Thickness(9, 0, 12, 0);
        fileName.VerticalAlignment = VerticalAlignment.Center;
        menu.Children.Add(fileName);

        var toolbar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 26, 27, 30)),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(5),
            Margin = new Thickness(12),
            Visibility = Visibility.Hidden,
            Child = new Viewbox
            {
                StretchDirection = StretchDirection.DownOnly,
                Stretch = Stretch.Uniform,
                Child = menu
            }
        };
        toolbar.SizeChanged += (sender, args) => menu.Width = Math.Max(1270, toolbar.ActualWidth - 10);
        var toolbarZone = new Border
        {
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Top,
            Child = toolbar
        };
        Action updateToolbar = () => toolbar.Visibility = toolbarZone.IsMouseOver ||
            sortBy.IsDropDownOpen || sortDirection.IsDropDownOpen ? Visibility.Visible : Visibility.Hidden;
        toolbarZone.MouseEnter += (sender, args) => updateToolbar();
        toolbarZone.MouseLeave += (sender, args) => updateToolbar();
        sortBy.DropDownClosed += (sender, args) => updateToolbar();
        sortDirection.DropDownClosed += (sender, args) => updateToolbar();
        layout.Children.Add(toolbarZone);
        Content = layout;

        PreviewKeyDown += OnKeyDown;
        PreviewMouseWheel += OnMouseWheel;
        SourceInitialized += (sender, args) => NativeMethods.FillMonitor(new WindowInteropHelper(this).Handle, launchMonitor);
        ContentRendered += OnFirstRender;
        Closed += (sender, args) =>
        {
            slideshowPlaying = false;
            slideshowTimer.Stop();
            gifTimer.Stop();
            animation = null;
            if (browsing != null)
                browsing.Cancel();
            if (imageLoad != null)
                imageLoad.Cancel();
            SaveSettings();
        };
    }

    private static ComboBox AddChoice(DockPanel menu, string label, double width, int selected, params string[] choices)
    {
        var choice = new ComboBox
        {
            ItemsSource = choices,
            SelectedIndex = selected,
            Width = width,
            Height = 28,
            Margin = new Thickness(3, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = label
        };
        AutomationProperties.SetName(choice, label);
        DockPanel.SetDock(choice, Dock.Right);
        menu.Children.Add(choice);
        return choice;
    }

    private static Button AddButton(DockPanel menu, string content, string label, Action action, double width = 40, double fontSize = 19)
    {
        var button = new Button
        {
            Content = content,
            ToolTip = label,
            Width = width,
            Height = 34,
            Margin = new Thickness(2, 0, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(52, 54, 60)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontSize = fontSize
        };
        AutomationProperties.SetName(button, label);
        button.Click += (sender, args) => action();
        DockPanel.SetDock(button, Dock.Right);
        menu.Children.Add(button);
        return button;
    }

    private void OnFirstRender(object sender, EventArgs args)
    {
        ContentRendered -= OnFirstRender;
        if (initialPath == null)
            OpenFile();
        else
            OpenPath(initialPath);
    }

    private async void OnKeyDown(object sender, KeyEventArgs args)
    {
        if (deleting)
        {
            args.Handled = true;
            return;
        }
        if (sortBy.IsDropDownOpen || sortDirection.IsDropDownOpen)
            return;
        if (args.Key == Key.O && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            args.Handled = true;
            OpenFile();
            return;
        }
        if (slideshowInterval.IsKeyboardFocusWithin && (args.Key == Key.Left || args.Key == Key.Right))
            return;

        args.Handled = true;
        switch (args.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Left: await NavigateAsync(-1); break;
            case Key.Right: await NavigateAsync(1); break;
            default: args.Handled = false; break;
        }
    }

    private async void OnMouseWheel(object sender, MouseWheelEventArgs args)
    {
        if (sortBy.IsDropDownOpen || sortDirection.IsDropDownOpen)
            return;
        args.Handled = true;
        if (deleting)
            return;
        if (args.RightButton == MouseButtonState.Pressed)
        {
            wheelRemainder = 0;
            picture.ZoomAt(args.GetPosition(picture), (double)args.Delta / WheelStep);
            return;
        }
        wheelRemainder += args.Delta;
        int steps = wheelRemainder / WheelStep;
        wheelRemainder %= WheelStep;
        if (steps != 0)
            await NavigateAsync(-steps);
    }

    private void UpdateFileActions()
    {
        revealButton.IsEnabled = currentPath != null && !deleting;
        deleteButton.IsEnabled = revealButton.IsEnabled && imageLoad == null && !lookingUpFolder;
    }

    private void RevealCurrentImage()
    {
        if (currentPath == null)
            return;
        try
        {
            ShellFiles.Reveal(currentPath);
        }
        catch (Exception error)
        {
            if (!ImageFiles.IsReadError(error) && !(error is System.ComponentModel.Win32Exception))
                throw;
            SetMessage("Не удалось показать файл в Проводнике.\n" + error.Message);
        }
    }

    private async Task DeleteCurrentImageAsync()
    {
        if (!deleteButton.IsEnabled)
            return;

        string path = currentPath;
        deleting = true;
        slideshowTimer.Stop();
        UpdateFileActions();
        var layout = (UIElement)Content;
        try
        {
            var answer = MessageBox.Show(this, "Переместить «" + Path.GetFileName(path) + "» в Корзину?",
                "Удалить изображение", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
                return;

            layout.IsEnabled = false;
            if (!await EnsureSequenceAsync())
                return;

            ShellFiles.Recycle(path, new WindowInteropHelper(this).Handle);
            string next = sequence.RemoveCurrent();
            if (next != null)
            {
                await DisplayAsync(next);
            }
            else
            {
                SetSlideshowPlaying(false);
                ResetNavigation();
                gifTimer.Stop();
                animation = null;
                currentPath = null;
                fileName.Text = "";
                picture.Clear();
                UpdateResolution();
                Title = "WD Image Viewer";
                SetMessage("В папке больше нет изображений. Нажмите Ctrl+O, чтобы открыть файл.");
            }
        }
        catch (Exception error)
        {
            if (!ImageFiles.IsReadError(error))
                throw;
            SetMessage("Не удалось переместить файл в Корзину.\n" + error.Message);
        }
        finally
        {
            layout.IsEnabled = true;
            deleting = false;
            UpdateFileActions();
            ScheduleNextSlide();
        }
    }

    private void OpenFile()
    {
        SetSlideshowPlaying(false);
        var dialog = new OpenFileDialog
        {
            Title = "Открыть изображение",
            Filter = "Изображения|" + ImageFiles.Filter + "|Все файлы|*.*"
        };
        if (dialog.ShowDialog(this) == true)
            OpenPath(dialog.FileName);
        else if (currentPath == null)
            Close();
    }

    private async void OpenPath(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
        }
        catch (Exception error)
        {
            if (!(error is ArgumentException || error is NotSupportedException || error is IOException))
                throw;
            SetMessage("Некорректный путь к изображению.");
            return;
        }

        ResetNavigation();
        await DisplayAsync(path);
    }

    private void ResetNavigation()
    {
        if (browsing != null)
        {
            browsing.Cancel();
            browsing.Dispose();
        }
        browsing = new CancellationTokenSource();
        sequence = null;
        lookingUpFolder = false;
        pendingNavigation = 0;
        wheelRemainder = 0;
        UpdateFileActions();
    }

    private void SortChanged()
    {
        if (shuffleImages.IsChecked != true)
            RestartNavigationOrder();
    }

    private void RestartNavigationOrder()
    {
        ResetNavigation();
        ScheduleNextSlide();
    }

    private async Task DisplayAsync(string path, bool fullSize = false)
    {
        if (imageLoad != null)
            imageLoad.Cancel();

        var request = new CancellationTokenSource();
        imageLoad = request;
        if (!fullSize)
        {
            gifTimer.Stop();
            animation = null;
            picture.Reset();
            resolution.Text = "";
            currentPath = path;
            fileName.Text = Path.GetFileName(path);
            Title = fileName.Text + " — WD Image Viewer";
        }
        UpdateFileActions();
        SetMessage(fullSize ? null : "Загрузка изображения…");

        try
        {
            var dpi = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
            int pixelWidth = fullSize ? int.MaxValue : Math.Max(1, (int)Math.Round(ActualWidth * dpi.M11));
            int pixelHeight = fullSize ? int.MaxValue : Math.Max(1, (int)Math.Round(ActualHeight * dpi.M22));
            await decoder.WaitAsync(request.Token);
            try
            {
                var frame = await Task.Run(() => ImageFiles.Decode(path, pixelWidth, pixelHeight), request.Token);
                request.Token.ThrowIfCancellationRequested();
                picture.Show(frame);
                UpdateResolution();
                animation = frame.Animation;
                if (animation != null)
                    ScheduleGif();
                SetMessage(null);
            }
            finally
            {
                decoder.Release();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!ImageFiles.IsReadError(error))
                throw;
            if (!request.IsCancellationRequested)
            {
                if (fullSize)
                {
                    picture.Fit();
                    SetMessage("Не удалось загрузить изображение в полном размере.\n" + error.Message);
                }
                else
                {
                    picture.Clear();
                    SetMessage("Не удалось открыть «" + fileName.Text + "».\n" + error.Message);
                }
            }
        }
        finally
        {
            if (imageLoad == request)
            {
                imageLoad = null;
                UpdateFileActions();
                ScheduleNextSlide();
            }
            request.Dispose();
        }
    }

    private void UpdateResolution()
    {
        resolution.Text = picture.Resolution;
    }

    private void ScheduleGif()
    {
        if (!animation.HasNext) return;
        gifTimer.Interval = TimeSpan.FromMilliseconds(animation.Delay);
        gifTimer.Start();
    }

    private async void AdvanceGif(object sender, EventArgs args)
    {
        gifTimer.Stop();
        var active = animation;
        if (active == null) return;
        try
        {
            var frame = await Task.Run(() => active.NextFrame());
            if (active != animation) return;
            picture.UpdateFrame(frame);
            ScheduleGif();
        }
        catch (Exception error)
        {
            if (!ImageFiles.IsReadError(error)) throw;
            if (active == animation)
                SetMessage("Не удалось прочитать следующий кадр GIF.");
        }
    }

    private async Task NavigateAsync(int steps, int? slideshowRequest = null)
    {
        if (currentPath == null || deleting)
            return;
        slideshowTimer.Stop();
        pendingNavigation += steps;
        if (lookingUpFolder)
            return;

        if (!await EnsureSequenceAsync())
            return;

        steps = pendingNavigation;
        pendingNavigation = 0;
        bool automatic = steps == 0 && slideshowPlaying && slideshowRequest == slideshowRun;
        string next = sequence.Move(automatic ? 1 : steps, automatic && slideshowRepeat.IsChecked == true);
        if (next == null)
        {
            if (automatic)
                SetSlideshowPlaying(false);
            else
                ScheduleNextSlide();
            return;
        }

        await DisplayAsync(next);
    }

    private async Task<bool> EnsureSequenceAsync()
    {
        if (sequence != null)
            return true;

        lookingUpFolder = true;
        UpdateFileActions();
        var token = browsing.Token;
        var start = currentPath;
        bool shuffle = shuffleImages.IsChecked == true;
        ImageSort? sort = shuffle ? (ImageSort?)null : (ImageSort)sortBy.SelectedIndex;
        bool descending = sortDirection.SelectedIndex == 1;
        try
        {
            var files = await Task.Run(() => ImageFiles.ListFolder(start, sort, descending, token), token);
            token.ThrowIfCancellationRequested();
            sequence = new ImageSequence(files, start, shuffle ? random : null);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception error)
        {
            if (!ImageFiles.IsReadError(error))
                throw;
            if (!token.IsCancellationRequested)
            {
                pendingNavigation = 0;
                SetSlideshowPlaying(false);
                SetMessage("Не удалось прочитать папку.\n" + error.Message);
            }
            return false;
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                lookingUpFolder = false;
                UpdateFileActions();
            }
        }
    }

    private void SetSlideshowPlaying(bool playing)
    {
        slideshowPlaying = playing;
        if (playing)
            slideshowRun++;
        slideshowButton.Content = playing ? "Остановить" : "Слайдшоу";
        var label = playing ? "Остановить слайдшоу" : "Запустить слайдшоу";
        slideshowButton.ToolTip = label;
        AutomationProperties.SetName(slideshowButton, label);
        ScheduleNextSlide();
    }

    private void ScheduleNextSlide()
    {
        slideshowTimer.Stop();
        if (slideshowPlaying && !deleting && imageLoad == null && !lookingUpFolder)
        {
            slideshowTimer.Interval = TimeSpan.FromSeconds(slideshowInterval.Value);
            slideshowTimer.Start();
        }
    }

    private void SaveSettings()
    {
        int interval = (int)slideshowInterval.Value;
        bool repeat = slideshowRepeat.IsChecked == true;
        bool shuffleEnabled = shuffleImages.IsChecked == true;
        var sort = (ImageSort)sortBy.SelectedIndex;
        bool descending = sortDirection.SelectedIndex == 1;
        if (interval == initialInterval && repeat == initialRepeat && shuffleEnabled == initialShuffle &&
            sort == initialSort && descending == initialDescending)
            return;

        try
        {
            slideshowSettings.Reload();
            if (interval != initialInterval)
                slideshowSettings.IntervalSeconds = interval;
            if (repeat != initialRepeat)
                slideshowSettings.Repeat = repeat;
            if (shuffleEnabled != initialShuffle)
                slideshowSettings.Shuffle = shuffleEnabled;
            if (sort != initialSort)
                slideshowSettings.SortBy = sort;
            if (descending != initialDescending)
                slideshowSettings.Descending = descending;
            slideshowSettings.Save();
        }
        catch (ConfigurationErrorsException) { }
    }

    private void SetMessage(string text)
    {
        status.Text = text ?? String.Empty;
        message.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }
}

internal sealed class ImageSequence
{
    private readonly List<string> files;
    private int index;

    public ImageSequence(List<string> files, string current, Random random)
    {
        this.files = files;
        index = files.IndexOf(current);
        if (index < 0)
            index = files.FindIndex(path => String.Equals(path, current, StringComparison.OrdinalIgnoreCase));
        if (random == null)
            return;

        // Keep the open image first, then shuffle the remaining images for both navigation modes.
        Swap(0, index);
        index = 0;
        for (int i = files.Count - 1; i > 1; i--)
            Swap(i, random.Next(1, i + 1));
    }

    public string Move(int steps, bool repeat)
    {
        long target = (long)index + steps;
        int next = repeat && target >= files.Count ? 0 : (int)Math.Max(0, Math.Min(target, files.Count - 1));
        if (next == index)
            return null;
        index = next;
        return files[index];
    }

    public string RemoveCurrent()
    {
        files.RemoveAt(index);
        if (files.Count == 0)
            return null;
        index = Math.Min(index, files.Count - 1);
        return files[index];
    }

    private void Swap(int first, int second)
    {
        string path = files[first];
        files[first] = files[second];
        files[second] = path;
    }
}

internal enum ImageSort { Name, Modified, Size, Format }

internal sealed class SlideshowSettings : ApplicationSettingsBase
{
    [UserScopedSetting, DefaultSettingValue("Name")]
    public ImageSort SortBy
    {
        get { return (ImageSort)this["SortBy"]; }
        set { this["SortBy"] = value; }
    }

    [UserScopedSetting, DefaultSettingValue("False")]
    public bool Descending
    {
        get { return (bool)this["Descending"]; }
        set { this["Descending"] = value; }
    }

    [UserScopedSetting, DefaultSettingValue("False")]
    public bool Shuffle
    {
        get { return (bool)this["Shuffle"]; }
        set { this["Shuffle"] = value; }
    }

    [UserScopedSetting, DefaultSettingValue("5")]
    public int IntervalSeconds
    {
        get { return (int)this["IntervalSeconds"]; }
        set { this["IntervalSeconds"] = value; }
    }

    [UserScopedSetting, DefaultSettingValue("False")]
    public bool Repeat
    {
        get { return (bool)this["Repeat"]; }
        set { this["Repeat"] = value; }
    }
}

internal static class ImageFiles
{
    private static readonly string[] Extensions = { ".jpg", ".jpeg", ".jpe", ".png", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".webp" };
    private static readonly HashSet<string> Supported = new HashSet<string>(Extensions, StringComparer.OrdinalIgnoreCase);
    public static readonly string Filter = "*" + String.Join(";*", Extensions);

    public static List<string> ListFolder(string currentPath, ImageSort? sort, bool descending, CancellationToken token)
    {
        var files = new List<FolderImage>();
        bool containsCurrent = false;
        var folder = new DirectoryInfo(Path.GetDirectoryName(currentPath));
        foreach (var file in folder.EnumerateFiles())
        {
            token.ThrowIfCancellationRequested();
            if (!Supported.Contains(file.Extension))
                continue;
            files.Add(new FolderImage(file, sort));
            containsCurrent |= String.Equals(file.FullName, currentPath, StringComparison.OrdinalIgnoreCase);
        }

        if (!containsCurrent)
            files.Add(new FolderImage(new FileInfo(currentPath), sort, checkExists: true));

        if (sort.HasValue)
            files.Sort((left, right) => Compare(left, right, sort.Value, descending));
        token.ThrowIfCancellationRequested();
        return files.ConvertAll(file => file.Path);
    }

    private static int Compare(FolderImage left, FolderImage right, ImageSort sort, bool descending)
    {
        int order = 0;
        switch (sort)
        {
            case ImageSort.Modified:
            case ImageSort.Size:
                order = left.Value.CompareTo(right.Value);
                break;
            case ImageSort.Format:
                order = StringComparer.OrdinalIgnoreCase.Compare(left.Format, right.Format);
                break;
        }
        if (order != 0)
            return descending ? -Math.Sign(order) : order;

        order = NativeMethods.StrCmpLogicalW(left.Name, right.Name);
        if (order == 0)
            order = StringComparer.Ordinal.Compare(left.Name, right.Name);
        return sort == ImageSort.Name && descending ? -Math.Sign(order) : order;
    }

    private struct FolderImage
    {
        public readonly string Path, Name, Format;
        public readonly long Value;

        public FolderImage(FileInfo file, ImageSort? sort, bool checkExists = false)
        {
            Path = file.FullName;
            Name = file.Name;
            Format = null;
            Value = 0;
            if (sort == ImageSort.Format)
            {
                Format = file.Extension.ToLowerInvariant();
                if (Format == ".jpg" || Format == ".jpe")
                    Format = ".jpeg";
                else if (Format == ".tif")
                    Format = ".tiff";
            }
            else if (sort == ImageSort.Modified)
                Value = file.LastWriteTimeUtc.Ticks;
            else if (sort == ImageSort.Size && (!checkExists || file.Exists))
                Value = file.Length;
        }
    }

    public static DecodedImage Decode(string path, int viewportWidth, int viewportHeight)
    {
        if (String.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase))
            return WebPCodec.Decode(path, viewportWidth, viewportHeight);
        if (String.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase))
            return GifAnimation.Decode(path);

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var preview = decoder.Frames[0];
            int width = preview.PixelWidth;
            int height = preview.PixelHeight;
            int orientation = ReadOrientation(preview);
            bool rotated = orientation >= 5 && orientation <= 8;
            if (rotated)
            {
                int swap = viewportWidth;
                viewportWidth = viewportHeight;
                viewportHeight = swap;
            }

            double scale = Math.Min((double)viewportWidth / width, (double)viewportHeight / height);
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (scale < 1)
            {
                if (width >= height)
                    image.DecodePixelWidth = Math.Max(1, (int)Math.Ceiling(width * scale));
                else
                    image.DecodePixelHeight = Math.Max(1, (int)Math.Ceiling(height * scale));
            }
            image.EndInit();

            BitmapSource result = image;
            if (orientation >= 2 && orientation <= 8)
                result = new TransformedBitmap(image, new MatrixTransform(OrientationMatrices[orientation - 2]));
            result.Freeze();
            return new DecodedImage(result, rotated ? height : width, rotated ? width : height);
        }
    }

    private static int ReadOrientation(BitmapFrame frame)
    {
        try
        {
            var metadata = frame.Metadata as BitmapMetadata;
            if (metadata != null)
            {
                string query = metadata.Format == "jpg" ? "/app1/ifd/{ushort=274}" : "/ifd/{ushort=274}";
                object value = metadata.GetQuery(query);
                if (value is ushort)
                    return (ushort)value;
            }
        }
        catch (NotSupportedException) { }
        catch (FileFormatException) { }
        return 1;
    }

    private static readonly Matrix[] OrientationMatrices =
    {
        new Matrix(-1, 0, 0, 1, 0, 0),
        new Matrix(-1, 0, 0, -1, 0, 0),
        new Matrix(1, 0, 0, -1, 0, 0),
        new Matrix(0, 1, 1, 0, 0, 0),
        new Matrix(0, 1, -1, 0, 0, 0),
        new Matrix(0, -1, -1, 0, 0, 0),
        new Matrix(0, -1, 1, 0, 0, 0)
    };

    public static bool IsReadError(Exception error)
    {
        return error is IOException || error is UnauthorizedAccessException || error is NotSupportedException
            || error is ArgumentException || error is InvalidOperationException || error is COMException
            || error is OutOfMemoryException || error is OverflowException || error is InvalidDataException
            || error is FileFormatException;
    }
}

internal static class NativeMethods
{
    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int StrCmpLogicalW(string left, string right);

    internal static void FillMonitor(IntPtr window, IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        if (GetMonitorInfo(monitor, ref info))
        {
            var bounds = info.Monitor;
            const uint NoZOrderOrActivation = 0x0014;
            SetWindowPos(window, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Right - bounds.Left,
                bounds.Bottom - bounds.Top, NoZOrderOrActivation);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect WorkArea;
        public uint Flags;
    }
}
