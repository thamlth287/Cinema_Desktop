using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CinemaPOS.Customer;

// Motion belongs to the artwork only. Its hit target and the surrounding layout stay fixed.
internal sealed class CinemaMotion
{
    private readonly FrameworkElement artwork;
    private readonly TranslateTransform lift = new();
    private readonly RotateTransform tilt = new();
    private bool paused;
    private bool running;

    public static bool Enabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast
        && (RenderCapability.Tier >> 16) > 0;

    public CinemaMotion(FrameworkElement artwork, FrameworkElement target)
    {
        this.artwork = artwork;
        artwork.RenderTransformOrigin = new Point(.5, .5);
        artwork.RenderTransform = new TransformGroup { Children = { tilt, lift } };
        artwork.IsVisibleChanged += (_, _) => Update();
        artwork.Loaded += (_, _) => Update();
        artwork.Unloaded += (_, _) => Stop();
        target.MouseMove += (_, e) =>
        {
            if (!running || e.StylusDevice != null || target.ActualWidth <= 0) return;
            var x = e.GetPosition(target).X / target.ActualWidth;
            Tilt(Math.Clamp((x - .5) * 3, -1.5, 1.5));
        };
        target.MouseLeave += (_, _) => { if (running) Tilt(0); };
    }

    public void Pause(bool value)
    {
        paused = value;
        Update();
    }

    private void Tilt(double angle)
    {
        tilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(tilt.Angle, angle,
            TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void Update()
    {
        if (paused || !artwork.IsLoaded || !artwork.IsVisible || !Enabled) { Stop(); return; }
        if (running) return;
        running = true;
        lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -7, TimeSpan.FromSeconds(3.75))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    private void Stop()
    {
        running = false;
        lift.BeginAnimation(TranslateTransform.YProperty, null);
        tilt.BeginAnimation(RotateTransform.AngleProperty, null);
    }
}
