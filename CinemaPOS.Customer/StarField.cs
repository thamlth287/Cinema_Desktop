using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace CinemaPOS.Customer;

// The compositor fades two cached layers. No per-star timers or layout updates.
public sealed class StarField : Grid
{
    private Window? host;
    public StarField()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        var rng = new Random(137);
        for (int layer = 0; layer < 3; layer++)
        {
            var stars = new DrawingGroup();
            using (var dc = stars.Open())
            {
                for (int i = 0; i < (layer == 0 ? 440 : 85); i++)
                {
                    double x = rng.NextDouble() * 1500, y = rng.NextDouble() * 950;
                    double r = .45 + rng.NextDouble() * (layer == 0 ? .5 : 1.15);
                    dc.DrawEllipse(i % 3 == 0 ? Brushes.AliceBlue : Brushes.LightSkyBlue, null, new Point(x,y), r,r);
                }
            }
            stars.Freeze();
            Children.Add(new Rectangle { Fill = new DrawingBrush(stars) { Stretch = Stretch.UniformToFill },
                Opacity = layer == 0 ? .32 : .55 });
        }
        Loaded += (_, _) =>
        {
            host = Window.GetWindow(this);
            if (host != null) host.StateChanged += Update;
            Update(null, EventArgs.Empty);
        };
        Unloaded += (_, _) =>
        {
            if (host != null) host.StateChanged -= Update;
            host = null;
            Update(null, EventArgs.Empty);
        };
        IsVisibleChanged += (_, _) => Update(null, EventArgs.Empty);
    }

    private void Update(object? sender, EventArgs args)
    {
        bool play = IsVisible && host != null && host.WindowState != WindowState.Minimized && CinemaMotion.Enabled;
        for (int i = 1; i < Children.Count; i++)
        {
            var pulse = new DoubleAnimation(.18, .79, TimeSpan.FromSeconds(2 + i * 1.3))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            Children[i].BeginAnimation(OpacityProperty, play ? pulse : null);
        }
    }
}
