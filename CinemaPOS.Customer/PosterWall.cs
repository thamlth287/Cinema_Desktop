using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer;

public sealed class PosterWall : Decorator
{
    public static readonly DependencyProperty SlideProperty = DependencyProperty.Register(
        nameof(Slide), typeof(HeroSlide), typeof(PosterWall),
        new PropertyMetadata(null, (d, _) => ((PosterWall)d).SelectSlide()));

    public HeroSlide? Slide
    {
        get => (HeroSlide?)GetValue(SlideProperty);
        set => SetValue(SlideProperty, value);
    }

    private static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        "Position", typeof(double), typeof(PosterWall),
        new PropertyMetadata(0d, (d, e) => ((PosterWall)d).ArrangeFilms((double)e.NewValue)));

    private readonly Model3DGroup scene = new();
    private readonly List<(GeometryModel3D Model, MatrixTransform3D Pose)> panels = [];
    private HeroSlide[] films = [];
    private Material[] textures = [];
    private int target;
    internal int Direction { get; set; }

    public PosterWall()
    {
        // Camera looks down -Z. UV origin is the top left, +X is screen right.
        var mesh = new MeshGeometry3D
        {
            Positions = new Point3DCollection { new(-.94,.529,0), new(-.94,-.529,0), new(.94,-.529,0), new(.94,.529,0) },
            TextureCoordinates = new PointCollection { new(0,0), new(0,1), new(1,1), new(1,0) },
            TriangleIndices = new Int32Collection { 0,1,2,0,2,3 }
        };
        mesh.Freeze();
        scene.Children.Add(new AmbientLight(Colors.White));
        for (int i = 0; i < 5; i++)
        {
            var pose = new MatrixTransform3D();
            var panel = new GeometryModel3D { Geometry = mesh, Transform = pose };
            panels.Add((panel, pose));
            scene.Children.Add(panel);
        }
        var view = new Viewport3D
        {
            Camera = new PerspectiveCamera(new(0,0,3), new(0,0,-1), new(0,1,0), 63)
        };
        view.Children.Add(new ModelVisual3D { Content = scene });
        Child = new Viewbox { Stretch = Stretch.Uniform,
            Child = new Grid { Width = 1280, Height = 440, Children = { view } } };
        Loaded += (_, _) => SelectSlide();
    }

    private void SelectSlide()
    {
        if ((RenderCapability.Tier >> 16) == 0 || SystemParameters.HighContrast) return;
        if (Slide is not { } slide || DataContext is not HomeViewModel home || home.Slides.Count == 0) return;
        if (!films.SequenceEqual(home.Slides))
        {
            BeginAnimation(PositionProperty, null);
            films = home.Slides.ToArray();
            var converter = new ImageUrlConverter();
            textures = films.Select(f =>
            {
                var source = converter.Convert(f.Movie.Poster!, typeof(ImageSource), null!, CultureInfo.CurrentCulture);
                Brush brush = source is ImageSource art
                    ? new ImageBrush(art) { Stretch = Stretch.UniformToFill }
                    : Brushes.MidnightBlue;
                return (Material)new DiffuseMaterial(brush);
            }).ToArray();
            target = slide.Index;
            SetValue(PositionProperty, (double)target);
            ArrangeFilms(target);
            return;
        }

        int delta = (slide.Index - target % films.Length + films.Length) % films.Length;
        if (delta * 2 > films.Length || (delta * 2 == films.Length && Direction < 0)) delta -= films.Length;
        Direction = 0;
        if (delta == 0) return;
        target += delta;
        double start = (double)GetValue(PositionProperty);
        SetValue(PositionProperty, (double)target);
        BeginAnimation(PositionProperty, SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(480))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            } : null);
    }

    private void ArrangeFilms(double position)
    {
        if (textures.Length == 0) return;
        // Recycle only panels outside the camera frustum, including at the last/first boundary.
        for (int k = -2; k <= 2; k++)
        {
            int slot = (int)Math.Round(position) + k;
            var (model, pose) = panels[(slot % 5 + 5) % 5];
            if (textures.Length == 1 && k != 0) { model.Material = null; continue; }
            var texture = textures[(slot % textures.Length + textures.Length) % textures.Length];
            if (model.Material != texture) model.Material = texture;
            double offset = slot - position;
            var matrix = Matrix3D.Identity;
            matrix.Rotate(new Quaternion(new Vector3D(0,1,0), 34 * Math.Clamp(offset,-1,1)));
            matrix.Translate(new Vector3D(offset * 2.00, -.05 * offset * offset, -.6 * Math.Abs(offset)));
            pose.Matrix = matrix;
        }
    }
}
