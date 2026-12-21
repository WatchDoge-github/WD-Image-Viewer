using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class DecodedImage
{
    public readonly BitmapSource Bitmap;
    public readonly int Width, Height;
    public readonly GifAnimation Animation;

    public DecodedImage(BitmapSource bitmap, int width, int height, GifAnimation animation = null)
    {
        Bitmap = bitmap;
        Width = width;
        Height = height;
        Animation = animation;
    }
}

internal sealed class PictureView : Canvas
{
    private readonly Image image = new Image { Stretch = Stretch.Fill };
    private int width, height;
    private enum ViewMode { Fit, Fill, Actual, Custom }
    private ViewMode mode;
    private double manualScale;
    private bool rightWheelUsed, toggleFillOnRelease;
    // Positions and pan limits are in physical screen pixels, independent of file and Windows DPI.
    private double left, top, shownWidth, shownHeight;
    private Point lastPointer;

    public event Action ZoomChanged;
    public event Action ScaleChanged;
    private double scale;

    public PictureView()
    {
        Background = Brushes.Black;
        ClipToBounds = true;
        Children.Add(image);
        SizeChanged += (sender, args) => ArrangePicture();
        MouseLeftButtonDown += StartGesture;
        MouseRightButtonDown += (sender, args) =>
        {
            // Wait for release so a second press followed by scrolling only zooms.
            toggleFillOnRelease = args.ClickCount % 2 == 0 && !rightWheelUsed;
            rightWheelUsed = false;
            args.Handled = true;
        };
        MouseRightButtonUp += (sender, args) =>
        {
            if (toggleFillOnRelease && !rightWheelUsed) ToggleFill();
            toggleFillOnRelease = false;
            args.Handled = true;
        };
        MouseMove += Drag;
        MouseLeftButtonUp += (sender, args) => ReleaseMouseCapture();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ArrangePicture();
    }

    public string Resolution
    {
        get
        {
            if (width == 0) return "";
            string percent = (scale * 100).ToString(scale < 0.01 ? "0.###" : "0.#");
            return width + " × " + height + " пикс.  ·  " + percent + "%" + (mode == ViewMode.Actual ? " (1:1)" : "");
        }
    }

    public bool NeedsFullSize
    {
        get
        {
            var bitmap = image.Source as BitmapSource;
            return bitmap != null && mode != ViewMode.Fit &&
                (Math.Min(width, shownWidth) > bitmap.PixelWidth || Math.Min(height, shownHeight) > bitmap.PixelHeight);
        }
    }

    public void Show(DecodedImage picture)
    {
        width = picture.Width;
        height = picture.Height;
        image.Source = picture.Bitmap;
        ArrangePicture();
    }

    public void UpdateFrame(BitmapSource frame)
    {
        image.Source = frame;
    }

    public void Reset()
    {
        ReleaseMouseCapture();
        width = height = 0;
        mode = ViewMode.Fit;
        rightWheelUsed = toggleFillOnRelease = false;
        Cursor = null;
    }

    public void Clear()
    {
        Reset();
        image.Source = null;
    }

    public void Fit()
    {
        ReleaseMouseCapture();
        mode = ViewMode.Fit;
        ArrangePicture();
    }

    public void ToggleFill()
    {
        if (width == 0) return;
        if (mode == ViewMode.Fill)
            Fit();
        else
        {
            mode = ViewMode.Fill;
            ArrangePicture(center: true);
        }
        if (ZoomChanged != null) ZoomChanged();
    }

    public void ZoomAt(Point pointer, double steps)
    {
        rightWheelUsed = true;
        if (width == 0 || shownWidth == 0 || shownHeight == 0 || steps == 0) return;
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;
        var dpi = source.CompositionTarget.TransformToDevice;
        var anchor = dpi.Transform(pointer);
        double fit = Math.Min(ActualWidth * dpi.M11 / width, ActualHeight * dpi.M22 / height);
        double minimum = Math.Min(0.01, fit / 10);
        double maximum = Math.Max(32, fit * 4);
        manualScale = Math.Max(minimum, Math.Min(maximum, scale * Math.Pow(1.2, steps)));
        mode = ViewMode.Custom;
        ArrangePicture(anchor);
        if (IsMouseCaptured) lastPointer = anchor;
        if (ZoomChanged != null) ZoomChanged();
    }

    private Point DevicePoint(MouseEventArgs args)
    {
        return PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.Transform(args.GetPosition(this));
    }

    private void StartGesture(object sender, MouseButtonEventArgs args)
    {
        if (width == 0 || shownWidth == 0 || shownHeight == 0) return;
        Point p = DevicePoint(args);
        if (args.ClickCount % 2 == 0)
        {
            if (mode == ViewMode.Actual)
                Fit();
            else
            {
                mode = ViewMode.Actual;
                ArrangePicture(p);
            }
            args.Handled = true;
            if (ZoomChanged != null) ZoomChanged();
        }
        else if (mode != ViewMode.Fit)
        {
            lastPointer = p;
            CaptureMouse();
        }
    }

    private void Drag(object sender, MouseEventArgs args)
    {
        if (!IsMouseCaptured || mode == ViewMode.Fit) return;
        Point p = DevicePoint(args);
        left += p.X - lastPointer.X;
        top += p.Y - lastPointer.Y;
        lastPointer = p;
        ArrangePicture();
    }

    private double Position(double start, double size, double viewport, bool center)
    {
        double space = viewport - size;
        if (center || (space >= 0 && mode != ViewMode.Custom)) return Math.Round(space / 2);
        // A cursor anchor near the edge of a letterboxed image may need a margin
        // even after zooming past the size of the viewport.
        if (mode == ViewMode.Custom)
        {
            double visible = Math.Min(32, Math.Min(size, viewport));
            return Math.Round(Math.Max(visible - size, Math.Min(viewport - visible, start)));
        }
        return Math.Round(Math.Max(space, Math.Min(0, start)));
    }

    private void ArrangePicture(Point? anchor = null, bool center = false)
    {
        if (width == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;
        var dpi = source.CompositionTarget.TransformToDevice;
        double w = Math.Round(ActualWidth * dpi.M11), h = Math.Round(ActualHeight * dpi.M22);
        double newScale;
        switch (mode)
        {
            case ViewMode.Fill: newScale = Math.Max(w / width, h / height); break;
            case ViewMode.Actual: newScale = 1; break;
            case ViewMode.Custom: newScale = manualScale; break;
            default: newScale = Math.Min(w / width, h / height); break;
        }
        bool changed = newScale != scale;
        scale = newScale;
        double nextWidth = Math.Max(1, Math.Round(width * scale));
        double nextHeight = Math.Max(1, Math.Round(height * scale));
        if (anchor.HasValue)
        {
            Point p = anchor.Value;
            // In an empty margin, anchor to the closest edge of the picture.
            double x = Math.Max(0, Math.Min(shownWidth, p.X - left));
            double y = Math.Max(0, Math.Min(shownHeight, p.Y - top));
            left += x * (1 - nextWidth / shownWidth);
            top += y * (1 - nextHeight / shownHeight);
        }
        shownWidth = nextWidth;
        shownHeight = nextHeight;
        left = Position(left, shownWidth, w, center);
        top = Position(top, shownHeight, h, center);
        image.Width = shownWidth / dpi.M11;
        image.Height = shownHeight / dpi.M22;
        SetLeft(image, left / dpi.M11);
        SetTop(image, top / dpi.M22);
        RenderOptions.SetBitmapScalingMode(image, scale == 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        Cursor = mode == ViewMode.Custom || shownWidth > w || shownHeight > h ? Cursors.SizeAll : null;
        if (changed && ScaleChanged != null) ScaleChanged();
    }
}
