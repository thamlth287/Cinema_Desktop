using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using CinemaPOS.Customer.ViewModels;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer;

// One world for the overhead plan and the seated view. +X follows increasing
// seat numbers, +Y points up, +Z runs from the screen towards the back row.
public sealed class AuditoriumPreview : Decorator
{
    public static readonly DependencyProperty MapProperty = DependencyProperty.Register(
        nameof(Map), typeof(AppSeatMapDto), typeof(AuditoriumPreview),
        new PropertyMetadata(null, (d, _) => ((AuditoriumPreview)d).UpdateRoom()));
    public AppSeatMapDto? Map
    {
        get => (AppSeatMapDto?)GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    private static readonly DependencyPropertyKey FocusSeatKey = DependencyProperty.RegisterReadOnly(
        nameof(FocusSeat), typeof(SeatItem), typeof(AuditoriumPreview), new PropertyMetadata(null));
    public static readonly DependencyProperty FocusSeatProperty = FocusSeatKey.DependencyProperty;
    public SeatItem? FocusSeat => (SeatItem?)GetValue(FocusSeatProperty);

    private readonly PerspectiveCamera camera = new() { NearPlaneDistance = .06, FarPlaneDistance = 300 };
    private readonly Viewport3D view = new();
    private readonly Model3DGroup room = new();
    private readonly Dictionary<Model3D, int> hits = [];
    private readonly Dictionary<int, (Point3D Eye, GeometryModel3D Body)> seats = [];
    private readonly Dictionary<Brush, Material> palette = [];
    private readonly MeshGeometry3D upholstery = new(), trim = new();
    private readonly Material light = Paint(222, 239, 255, true);
    private readonly Material vipTrim = Paint(115, 165, 255, true);
    private readonly Material coupleTrim = Paint(205, 145, 255, true);
    private double span, length, screenWidth;
    private string? layout;
    private int? pointed;

    public event Action<int>? SeatPressed;
    public event Action? MapChanged;
    public bool Inspecting { get; set; }

    public AuditoriumPreview()
    {
        view.Camera = camera;
        view.Children.Add(new ModelVisual3D { Content = room });
        Child = view;
        ClipToBounds = true;
        // Shared solid geometry keeps the number of vertices independent of refreshes.
        Box(upholstery, 0,.37,0, .82,.24,.72);
        Box(upholstery, 0,.76,.34, .86,.79,.19);
        Box(upholstery, 0,1.15,.34, .74,.10,.18);
        foreach (int side in new[] { -1, 1 })
            Box(upholstery, side * .45,.47,0, .105,.38,.78);
        Box(trim, 0,1.21,.34, .69,.035,.16);
        upholstery.Freeze();
        trim.Freeze();
        SizeChanged += (_, _) => { if (FocusSeat == null) Overview(false); };
        MouseMove += (_, e) =>
        {
            if (FocusSeat != null) return;
            var hit = VisualTreeHelper.HitTest(view, e.GetPosition(view)) as RayMeshGeometry3DHitTestResult;
            Hover(hit != null && hits.TryGetValue(hit.ModelHit, out int id) ? id : null);
        };
        MouseLeave += (_, _) => Hover(null);
        MouseLeftButtonDown += (_, e) =>
        {
            if (FocusSeat != null) return;
            var hit = VisualTreeHelper.HitTest(view, e.GetPosition(view)) as RayMeshGeometry3DHitTestResult;
            if (hit == null || !hits.TryGetValue(hit.ModelHit, out int id)) return;
            Hover(null);
            if (Inspecting) Visit(id);
            else SeatPressed?.Invoke(id);
            e.Handled = true;
        };
    }

    internal void HighlightSeat(int? id)
    {
        if (FocusSeat == null) Hover(id);
    }

    private void Hover(int? id)
    {
        if (pointed == id) return;
        if (pointed is int old && seats.TryGetValue(old, out var previous) &&
            Map?.Seats.FirstOrDefault(s => s.Id == old) is { } seat)
            previous.Body.Material = SeatMaterial(seat);
        pointed = id;
        if (id.HasValue && seats.ContainsKey(id.Value) && Map?.Seats.FirstOrDefault(s => s.Id == id) is { } item)
        {
            seats[item.Id].Body.Material = light;
            ToolTip = Inspecting ? $"{item.Row}{item.Number} · Xem từ ghế này" : new SeatItem(item).Tooltip;
            Cursor = Cursors.Hand;
        }
        else { ToolTip = null; Cursor = Cursors.Arrow; }
    }

    // Map has already changed when Hover(null) clears the previous highlight.
    // The first held seat can introduce a status absent from the old palette.
    private Material SeatMaterial(SeatDto seat)
    {
        var brush = SeatBrushConverter.For(seat.Status, seat.SeatType, seat.CoupleGroup.HasValue);
        if (palette.TryGetValue(brush, out var material)) return material;
        material = new DiffuseMaterial(brush);
        material.Freeze();
        palette.Add(brush, material);
        return material;
    }

    private void UpdateRoom()
    {
        Hover(null);
        MapChanged?.Invoke();
        if (Map is not { } map || map.Seats.Count == 0)
        {
            room.Children.Clear();
            seats.Clear();
            hits.Clear();
            layout = null;
            SetValue(FocusSeatKey, null);
            return;
        }
        var key = string.Join(";", map.Seats.Select(s =>
            $"{s.Id}/{s.Row}/{s.Number}/{s.SeatType}/{s.CoupleGroup}/{s.Status == SeatStatus.Blocked}"));
        bool rebuild = layout != key;
        if (rebuild)
        {
            layout = key;
            room.Children.Clear();
            hits.Clear();
            seats.Clear();
            var rows = map.Seats.Select(s => s.Row).Distinct().Order().ToList();
            int first = map.Seats.Min(s => s.Number), last = map.Seats.Max(s => s.Number);
            span = (last - first + 1) * 1.12 + 1.8;
            length = 5 + rows.Count * 1.45;
            screenWidth = span * .8;
            room.Children.Add(new AmbientLight(Color.FromRgb(123, 134, 163)));
            room.Children.Add(new DirectionalLight(Colors.White, new Vector3D(.32,-1,.52)));
            var floor = Paint(21, 29, 49);
            var aisle = Paint(51, 128, 239, true);
            Block(floor, 0,-.16,length/2, span,.28,length);
            Block(Paint(8,14,32), 0,2.5,-.2, span,5.2,.32);
            Block(light, 0,2.65,0, screenWidth,3.3,.06);
            for (int row = 0; row < rows.Count; row++)
            {
                double z = 5 + row * 1.45, y = row * .21;
                Block(floor, 0,y-.15,z, span,.3,1.46);
                foreach (int sign in new[] { -1, 1 })
                    Block(aisle, sign * (span/2 - .48),y+.012,z, .055,.02,1.12);
            }
            foreach (var seat in map.Seats.Where(s => s.Status != SeatStatus.Blocked))
            {
                int row = rows.IndexOf(seat.Row);
                double x = (seat.Number - (first + last) * .5) * 1.12;
                double y = row * .21, z = 5 + row * 1.45;
                var pose = new TranslateTransform3D(x,y,z);
                var body = new GeometryModel3D { Geometry = upholstery, Transform = pose };
                var edge = new GeometryModel3D(trim, seat.CoupleGroup.HasValue ? coupleTrim :
                    seat.SeatType.Equals("VIP", StringComparison.OrdinalIgnoreCase) ? vipTrim : floor) { Transform = pose };
                room.Children.Add(body);
                room.Children.Add(edge);
                hits[body] = hits[edge] = seat.Id;
                seats[seat.Id] = (new Point3D(x,y+1.33,z),body);
            }
            Overview(false);
        }
        foreach (var s in map.Seats)
        {
            if (!seats.TryGetValue(s.Id, out var chair)) continue;
            chair.Body.Material = SeatMaterial(s);
        }
        if (FocusSeat is { } focus)
        {
            var updated = map.Seats.FirstOrDefault(s => s.Id == focus.Seat.Id);
            if (updated == null || !seats.ContainsKey(updated.Id)) Overview(false);
            else SetValue(FocusSeatKey, new SeatItem(updated));
        }
    }

    public void Overview(bool animate)
    {
        SetValue(FocusSeatKey, null);
        if (ActualHeight <= 0 || length <= 0) return;
        double aspect = ActualWidth / ActualHeight;
        double distance = Math.Max(span * 1.14, (length + 4) * aspect) * .92;
        var center = new Point3D(0,1,length * .51);
        var eye = center + new Vector3D(0, distance * .91, distance * .42);
        Move(eye, center - eye, 62, animate);
    }

    internal void Visit(int id)
    {
        if (!Inspecting || !seats.TryGetValue(id, out var chair) || Map?.Seats.FirstOrDefault(s => s.Id == id) is not { } seat) return;
        Hover(null);
        SetValue(FocusSeatKey, new SeatItem(seat));
        var eye = chair.Eye;
        // Turn partway toward the centre without mirroring the screen at side seats.
        var aim = new Point3D(eye.X * .28, 2.65, 0);
        double fov = Math.Atan((screenWidth * .58 + Math.Abs(aim.X)) / eye.Z) * 360 / Math.PI;
        Move(eye, aim - eye, Math.Clamp(fov, 52, 115), true);
    }

    private void Move(Point3D eye, Vector3D direction, double fov, bool animate)
    {
        direction.Normalize();
        var time = new Duration(TimeSpan.FromMilliseconds(animate && SystemParameters.ClientAreaAnimation ? (FocusSeat == null ? 320 : 440) : 0));
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        camera.BeginAnimation(ProjectionCamera.PositionProperty, new Point3DAnimation(camera.Position, eye, time) { EasingFunction = ease });
        camera.BeginAnimation(ProjectionCamera.LookDirectionProperty, new Vector3DAnimation(camera.LookDirection, direction, time) { EasingFunction = ease });
        camera.BeginAnimation(PerspectiveCamera.FieldOfViewProperty, new DoubleAnimation(camera.FieldOfView, fov, time) { EasingFunction = ease });
    }

    private static Material Paint(byte r, byte g, byte b, bool glow = false)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r,g,b));
        Material result = glow ? new EmissiveMaterial(brush) : new DiffuseMaterial(brush);
        result.Freeze();
        return result;
    }

    private void Block(Material material, double x, double y, double z, double w, double h, double d)
    {
        var mesh = new MeshGeometry3D();
        Box(mesh,x,y,z,w,h,d);
        mesh.Freeze();
        room.Children.Add(new GeometryModel3D(mesh,material));
    }

    private static void Box(MeshGeometry3D mesh, double x, double y, double z, double w, double h, double d)
    {
        var center = new Point3D(x,y,z);
        var a = new Vector3D(w/2,0,0);
        var b = new Vector3D(0,h/2,0);
        var c = new Vector3D(0,0,d/2);
        void Face(Vector3D offset, Vector3D right, Vector3D up)
        {
            int n = mesh.Positions.Count;
            var p = center + offset;
            mesh.Positions.Add(p-right+up);
            mesh.Positions.Add(p-right-up);
            mesh.Positions.Add(p+right-up);
            mesh.Positions.Add(p+right+up);
            mesh.TextureCoordinates.Add(new(0,0));
            mesh.TextureCoordinates.Add(new(0,1));
            mesh.TextureCoordinates.Add(new(1,1));
            mesh.TextureCoordinates.Add(new(1,0));
            foreach (int i in new[] { 0,1,2,0,2,3 }) mesh.TriangleIndices.Add(n+i);
        }
        Face(c,a,b); Face(-c,-a,b);
        Face(a,-c,b); Face(-a,c,b);
        Face(b,a,-c); Face(-b,a,c);
    }
}
