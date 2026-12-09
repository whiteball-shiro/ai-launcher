using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace AILauncher.Views
{
    internal sealed class WindowMotion : Window
    {
        private readonly Canvas _canvas = new Canvas { IsHitTestVisible = false };
        private readonly Image _image = new Image { Stretch = Stretch.Fill };
        private readonly Image _destinationImage = new Image { Stretch = Stretch.Fill, Opacity = 0 };
        private readonly Grid _picture = new Grid();
        private readonly ScaleTransform _pictureScale = new ScaleTransform();
        private readonly TranslateTransform _picturePosition = new TranslateTransform();
        private Point _screenOrigin;
        private Rect _bounds = Rect.Empty;
        private double _scaleX;
        private double _scaleY;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowStyle(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowStyle(IntPtr window, int index, int value);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct ScreenPoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr window, ref ScreenPoint point);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        internal static void DisableNativeTransitions(IntPtr window)
        {
            const int transitionsForceDisabled = 3;
            int disabled = 1;
            DwmSetWindowAttribute(window, transitionsForceDisabled, ref disabled, sizeof(int));
        }

        internal static bool SetCloak(IntPtr window, bool cloaked)
        {
            const int cloak = 13;
            int value = cloaked ? 1 : 0;
            return DwmSetWindowAttribute(window, cloak, ref value, sizeof(int)) == 0;
        }

        internal WindowMotion()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true;
            Width = Height = 1;
            Content = _canvas;
            var transform = new TransformGroup();
            transform.Children.Add(_pictureScale);
            transform.Children.Add(_picturePosition);
            _picture.RenderTransform = transform;
            _picture.Children.Add(_image);
            _picture.Children.Add(_destinationImage);
            _canvas.Children.Add(_picture);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr handle = new WindowInteropHelper(this).Handle;
            DisableNativeTransitions(handle);
            const int exStyle = -20;
            const int noActivate = 0x08000000;
            const int toolWindow = 0x80;
            const int transparentInput = 0x20;
            SetWindowStyle(handle, exStyle, GetWindowStyle(handle, exStyle) | noActivate | toolWindow | transparentInput);
        }

        internal static Rect ScreenBounds(FrameworkElement element)
        {
            return new Rect(element.PointToScreen(new Point(0, 0)),
                element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
        }

        internal static BitmapSource Capture(FrameworkElement element)
        {
            Rect bounds = ScreenBounds(element);
            int width = Math.Max(1, (int)Math.Ceiling(bounds.Width));
            int height = Math.Max(1, (int)Math.Ceiling(bounds.Height));
            var image = new RenderTargetBitmap(width, height, 96 * width / element.ActualWidth,
                96 * height / element.ActualHeight, PixelFormats.Pbgra32);
            image.Render(element);
            image.Freeze();
            return image;
        }

        internal void Begin(BitmapSource source, BitmapSource destination, Rect from, Rect to,
            double fromOpacity, double toOpacity, Action onComplete)
        {
            _image.Source = source;
            _destinationImage.Source = destination;
            Place(Rect.Union(from, to));
            SetPictureSize(to);
            SetPictureFrame(from, fromOpacity);
            if (!IsVisible) Show();
            var duration = new Duration(TimeSpan.FromMilliseconds(245));
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            DoubleAnimation progress = Animate(_picturePosition.X,
                (to.Left - _screenOrigin.X) / _scaleX, duration, ease);
            progress.Completed += delegate
            {
                SetPictureFrame(to, toOpacity);
                if (destination != null)
                {
                    _destinationImage.BeginAnimation(OpacityProperty, null);
                    _destinationImage.Opacity = 1;
                }
                onComplete();
            };
            _picturePosition.BeginAnimation(TranslateTransform.XProperty, progress);
            Start(_picturePosition, TranslateTransform.YProperty, _picturePosition.Y,
                (to.Top - _screenOrigin.Y) / _scaleY, duration, ease);
            Start(_pictureScale, ScaleTransform.ScaleXProperty, _pictureScale.ScaleX, 1, duration, ease);
            Start(_pictureScale, ScaleTransform.ScaleYProperty, _pictureScale.ScaleY, 1, duration, ease);
            Start(_picture, OpacityProperty, fromOpacity, toOpacity, duration, ease);
            if (destination != null)
            {
                var fade = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(150)))
                {
                    BeginTime = TimeSpan.FromMilliseconds(72),
                    EasingFunction = ease
                };
                _destinationImage.BeginAnimation(OpacityProperty, fade);
            }
        }

        internal void Hold(BitmapSource source, Rect bounds, Rect canvasBounds)
        {
            _image.Source = source;
            Place(Rect.Union(bounds, canvasBounds));
            SetPictureSize(bounds);
            SetPictureFrame(bounds, 1);
            Show();
        }

        private void Place(Rect bounds)
        {
            bounds.Inflate(2, 2);
            if (!_bounds.IsEmpty && _bounds.Contains(bounds))
                return;

            _bounds = new Rect(Math.Floor(bounds.Left), Math.Floor(bounds.Top),
                Math.Ceiling(bounds.Right) - Math.Floor(bounds.Left),
                Math.Ceiling(bounds.Bottom) - Math.Floor(bounds.Top));

            IntPtr handle = new WindowInteropHelper(this).EnsureHandle();
            SetWindowPos(handle, IntPtr.Zero, (int)_bounds.X, (int)_bounds.Y,
                (int)_bounds.Width, (int)_bounds.Height, 0x0014); // No activation or Z-order change.
            Matrix device = HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice;
            _scaleX = device.M11;
            _scaleY = device.M22;
            var origin = new ScreenPoint();
            ClientToScreen(handle, ref origin);
            _screenOrigin = new Point(origin.X, origin.Y);
        }

        private void SetPictureSize(Rect rect)
        {
            _picture.Width = rect.Width / _scaleX;
            _picture.Height = rect.Height / _scaleY;
        }

        private void SetPictureFrame(Rect rect, double opacity)
        {
            _picturePosition.BeginAnimation(TranslateTransform.XProperty, null);
            _picturePosition.BeginAnimation(TranslateTransform.YProperty, null);
            _pictureScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _pictureScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _picture.BeginAnimation(OpacityProperty, null);
            _picturePosition.X = (rect.Left - _screenOrigin.X) / _scaleX;
            _picturePosition.Y = (rect.Top - _screenOrigin.Y) / _scaleY;
            _pictureScale.ScaleX = rect.Width / (_scaleX * _picture.Width);
            _pictureScale.ScaleY = rect.Height / (_scaleY * _picture.Height);
            _picture.Opacity = opacity;
        }

        private static DoubleAnimation Animate(double from, double to, Duration duration, IEasingFunction ease)
        {
            return new DoubleAnimation(from, to, duration) { EasingFunction = ease };
        }

        private static void Start(IAnimatable element, DependencyProperty property, double from, double to,
            Duration duration, IEasingFunction ease)
        {
            element.BeginAnimation(property, Animate(from, to, duration, ease));
        }
    }
}
