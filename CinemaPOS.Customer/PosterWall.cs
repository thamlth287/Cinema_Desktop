using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer;

// The centre image stays in the accessible hero button. Two angled wings show adjacent films.
public sealed class PosterWall : Decorator
{
    public static readonly DependencyProperty SlideProperty = DependencyProperty.Register(
        nameof(Slide), typeof(HeroSlide), typeof(PosterWall),
        new PropertyMetadata(null, (d, _) => ((PosterWall)d).RefreshWall()));

    public HeroSlide? Slide
    {
        get => (HeroSlide?)GetValue(SlideProperty);
        set => SetValue(SlideProperty, value);
    }

    private void RefreshWall()
    {
        Child = null;
        if (Slide is not { } current || DataContext is not HomeViewModel home || home.Slides.Count < 2) return;
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Colors.White));
        var converter = new ImageUrlConverter();
        foreach (var sign in new[] { -1, 1 })
        {
            var slides = home.Slides;
            var movie = slides[(current.Index + sign + slides.Count) % slides.Count].Movie;
            if (movie.Poster is not { } poster ||
                converter.Convert(poster, typeof(ImageSource), null!, CultureInfo.CurrentCulture) is not ImageSource art) continue;
            // Coordinates at the rear plane span -1 to 1. Outer edges lean toward the viewer.
            double x1 = sign < 0 ? -.86 : .61, x2 = sign < 0 ? -.61 : .86;
            double z1 = sign < 0 ? .35 : 0, z2 = sign < 0 ? 0 : .35;
            var mesh = new MeshGeometry3D
            {
                Positions = new Point3DCollection
                {
                    new(x1, .255, z1), new(x1, -.255, z1), new(x2, -.255, z2), new(x2, .255, z2)
                },
                TextureCoordinates = new PointCollection { new(0, 0), new(0, 1), new(1, 1), new(1, 0) },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 }
            };
            var brush = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            scene.Children.Add(new GeometryModel3D(mesh, new DiffuseMaterial(brush)));
        }
        var camera = new PerspectiveCamera(new Point3D(0, 0, 2), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 53.13);
        var viewport = new Viewport3D { Camera = camera };
        viewport.Children.Add(new ModelVisual3D { Content = scene });
        Child = new Viewbox { Stretch = Stretch.Fill, Child = new Grid { Width = 1440, Height = 400, Children = { viewport } } };
        if (SystemParameters.ClientAreaAnimation)
            camera.BeginAnimation(PerspectiveCamera.FieldOfViewProperty,
                new DoubleAnimation(55, 53.13, TimeSpan.FromMilliseconds(410)) { EasingFunction = new CubicEase() });
    }
}
