using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace TraQ.Windows.Views;

public sealed partial class SidebarSplitter : Grid
{
    private readonly Border _indicator;
    private bool _dragging;
    private double _lastX;

    internal event Action<double>? DragDelta;

    public SidebarSplitter()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

        _indicator = new Border
        {
            Width = 2,
            Height = 36,
            CornerRadius = new CornerRadius(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0
        };
        if (Application.Current.Resources.TryGetValue("ControlStrongFillColorDefaultBrush", out var brush)
            && brush is Brush indicatorBrush)
        {
            _indicator.Background = indicatorBrush;
        }
        Children.Add(_indicator);

        PointerEntered += OnPointerEntered;
        PointerExited += OnPointerExited;
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += OnPointerCaptureLost;
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            _indicator.Opacity = 0.5;
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            _indicator.Opacity = 0;
        }
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = CapturePointer(e.Pointer);
        if (_dragging)
        {
            _lastX = e.GetCurrentPoint(null).Position.X;
            _indicator.Opacity = 0.9;
            e.Handled = true;
        }
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var x = e.GetCurrentPoint(null).Position.X;
        var delta = x - _lastX;
        if (delta != 0)
        {
            _lastX = x;
            DragDelta?.Invoke(delta);
        }
        e.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        ReleasePointerCapture(e.Pointer);
        _indicator.Opacity = 0.5;
        e.Handled = true;
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _dragging = false;
        _indicator.Opacity = 0;
    }
}
