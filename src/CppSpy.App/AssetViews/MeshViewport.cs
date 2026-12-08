using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class MeshViewport : Grid, IDisposable
{
    private const double OrbitSpeed = 0.01;
    private const double PanSpeed = 0.0015;
    private const double ZoomBase = 0.999;
    private const double MaxPitch = 1.5;

    private readonly MeshScene _scene;
    private readonly MeshReader.MeshData? _mesh;
    private readonly AssetCatalog _catalog;
    private readonly RendererIndex _index;
    private readonly Viewport3D _viewport = new();
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 45 };
    private readonly ModelVisual3D _solidVisual = new();
    private readonly ModelVisual3D _wireVisual = new();
    private readonly ModelVisual3D _normalVisual = new();
    private readonly ModelVisual3D _skeletonVisual = new();
    private readonly Border _surface;
    private readonly ComboBox _sets = new() { MinWidth = 180, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _wireframe = new() { Content = "wireframe", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _paint = new() { Content = "vertex colours", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _skeletonBox = new() { Content = "skeleton", Margin = new Thickness(0, 0, 12, 0), IsEnabled = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _normals = new() { Content = "normals", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _info = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private Point _last;
    private bool _orbiting;
    private bool _panning;
    private double _yaw;
    private double _pitch;
    private double _distance;
    private Point3D _target;
    private Model3DGroup? _textured;
    private int _generation;

    public MeshViewport(MeshScene scene, MeshReader.MeshData? mesh, AssetCatalog catalog, RendererIndex index, IReadOnlyList<RendererUse> uses)
    {
        _scene = scene;
        _mesh = mesh;
        _catalog = catalog;
        _index = index;
        _target = scene.Center;
        _viewport.Camera = _camera;
        _viewport.Children.Add(_solidVisual);
        _viewport.Children.Add(new ModelVisual3D { Content = scene.Lights });
        _wireVisual.Content = scene.Wire;
        _normalVisual.Content = scene.Normals;
        _surface = new Border { Background = Brushes.Transparent, Child = _viewport };
        _surface.MouseLeftButtonDown += OnLeftDown;
        _surface.MouseRightButtonDown += OnRightDown;
        _surface.MouseLeftButtonUp += OnButtonUp;
        _surface.MouseRightButtonUp += OnButtonUp;
        _surface.MouseMove += OnMove;
        _surface.MouseWheel += OnWheel;
        _wireframe.IsEnabled = scene.Wire is not null;
        _normals.IsEnabled = scene.Normals is not null;
        _paint.IsEnabled = scene.Painted is not null;
        _wireframe.Checked += (_, _) => Show(_wireVisual, true);
        _wireframe.Unchecked += (_, _) => Show(_wireVisual, false);
        _skeletonBox.Checked += (_, _) => Show(_skeletonVisual, true);
        _skeletonBox.Unchecked += (_, _) => Show(_skeletonVisual, false);
        _normals.Checked += (_, _) => Show(_normalVisual, true);
        _normals.Unchecked += (_, _) => Show(_normalVisual, false);
        _paint.Checked += (_, _) => ApplyContent();
        _paint.Unchecked += (_, _) => ApplyContent();
        var reset = new Button { Content = "reset view", Padding = new Thickness(8, 1, 8, 1), VerticalAlignment = VerticalAlignment.Center };
        reset.Click += (_, _) => ResetView();
        _info.Text = InfoText(scene);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        if (uses.Count > 0)
        {
            _sets.Items.Add(new ComboBoxItem { Content = "untextured" });
            foreach (var use in uses) _sets.Items.Add(new ComboBoxItem { Content = UseLabel(use), Tag = use });
            _sets.SelectionChanged += (_, _) => ShowUse((_sets.SelectedItem as ComboBoxItem)?.Tag as RendererUse);
            bar.Children.Add(_sets);
        }
        bar.Children.Add(_wireframe);
        bar.Children.Add(_paint);
        bar.Children.Add(_skeletonBox);
        bar.Children.Add(_normals);
        bar.Children.Add(reset);
        bar.Children.Add(_info);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(_surface);
        Children.Add(bar);
        SetRow(bar, 1);
        ApplyContent();
        ResetView();
        if (uses.Count > 0) _sets.SelectedIndex = 1;
    }

    public void Dispose()
    {
        _viewport.Children.Clear();
    }

    private static string UseLabel(RendererUse use)
    {
        string name = use.GameObject?.Name ?? use.Renderer.Name;
        return $"{(string.IsNullOrEmpty(name) ? "renderer" : name)} ({use.Materials.Count} materials)";
    }

    private static string InfoText(MeshScene scene)
    {
        string text = $"{scene.VertexCount} vertices, {scene.TriangleCount} triangles, {scene.SubMeshCount} submeshes";
        if (scene.SkippedSubMeshes > 0) text += $", {scene.SkippedSubMeshes} skipped";
        if (scene.Wire is null) text += ", wireframe is off for this mesh";
        if (scene.Note is not null) text += "; " + scene.Note;
        return text;
    }

    private void ApplyContent()
    {
        _solidVisual.Content = _paint.IsChecked == true && _scene.Painted is not null ? _scene.Painted : _textured ?? _scene.Solid;
    }

    private async void ShowUse(RendererUse? use)
    {
        int generation = ++_generation;
        if (use is null)
        {
            _textured = null;
            _skeletonVisual.Content = null;
            _skeletonBox.IsEnabled = false;
            _skeletonBox.IsChecked = false;
            ApplyContent();
            return;
        }
        try
        {
            var (built, skeleton) = await Task.Run(() => (MeshTextured.Build(_mesh!, use, _catalog, _index), MeshSkeleton.Build(_mesh!, use, _index)));
            if (generation != _generation) return;
            _textured = built.IsOk ? built.Value : null;
            if (!built.IsOk) _info.Text = InfoText(_scene) + "; " + built.Error;
            _skeletonVisual.Content = skeleton;
            _skeletonBox.IsEnabled = skeleton is not null;
            if (skeleton is null) _skeletonBox.IsChecked = false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (generation != _generation) return;
            _textured = null;
            _info.Text = InfoText(_scene) + "; failed to build textures: " + exception.Message;
        }
        ApplyContent();
    }

    private void Show(ModelVisual3D visual, bool on)
    {
        if (on && !_viewport.Children.Contains(visual)) _viewport.Children.Add(visual);
        else if (!on) _viewport.Children.Remove(visual);
    }

    private void ResetView()
    {
        _yaw = 0.6;
        _pitch = 0.3;
        _distance = _scene.Radius * 2.8;
        _target = _scene.Center;
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        double cosPitch = Math.Cos(_pitch);
        var position = new Point3D(
            _target.X + _distance * cosPitch * Math.Sin(_yaw),
            _target.Y + _distance * Math.Sin(_pitch),
            _target.Z + _distance * cosPitch * Math.Cos(_yaw));
        _camera.Position = position;
        _camera.LookDirection = _target - position;
        _camera.UpDirection = new Vector3D(0, 1, 0);
        _camera.NearPlaneDistance = _scene.Radius * 0.01;
        _camera.FarPlaneDistance = _scene.Radius * 100;
    }

    private void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        _orbiting = true;
        _last = e.GetPosition(_surface);
        _surface.CaptureMouse();
    }

    private void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        _panning = true;
        _last = e.GetPosition(_surface);
        _surface.CaptureMouse();
    }

    private void OnButtonUp(object sender, MouseButtonEventArgs e)
    {
        _orbiting = false;
        _panning = false;
        if (_surface.IsMouseCaptured) _surface.ReleaseMouseCapture();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_orbiting && !_panning) return;
        var position = e.GetPosition(_surface);
        double dx = position.X - _last.X;
        double dy = position.Y - _last.Y;
        _last = position;
        if (_orbiting)
        {
            _yaw -= dx * OrbitSpeed;
            _pitch = Math.Clamp(_pitch + dy * OrbitSpeed, -MaxPitch, MaxPitch);
        }
        else
        {
            Pan(dx, dy);
        }
        UpdateCamera();
    }

    private void Pan(double dx, double dy)
    {
        var look = _camera.LookDirection;
        look.Normalize();
        var right = Vector3D.CrossProduct(look, new Vector3D(0, 1, 0));
        right.Normalize();
        var up = Vector3D.CrossProduct(right, look);
        up.Normalize();
        _target += (-right * dx + up * dy) * (_distance * PanSpeed);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * Math.Pow(ZoomBase, e.Delta), _scene.Radius * 0.05, _scene.Radius * 50);
        UpdateCamera();
        e.Handled = true;
    }
}
