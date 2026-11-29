using Microsoft.Maui.Controls.Shapes;

namespace FacultyMonitoring.Controls;

/// <summary>A round profile picture. Shows the person's initials when there is no (verified) photo.</summary>
public class Avatar : ContentView
{
    public static readonly BindableProperty PhotoPathProperty = BindableProperty.Create(
        nameof(PhotoPath), typeof(string), typeof(Avatar), "", propertyChanged: (b, _, _) => ((Avatar)b).Refresh());

    public static readonly BindableProperty DisplayNameProperty = BindableProperty.Create(
        nameof(DisplayName), typeof(string), typeof(Avatar), "", propertyChanged: (b, _, _) => ((Avatar)b).Refresh());

    public static readonly BindableProperty SizeProperty = BindableProperty.Create(
        nameof(Size), typeof(double), typeof(Avatar), 56d, propertyChanged: (b, _, _) => ((Avatar)b).Refresh());

    private readonly Border _border;
    private readonly Label _initials;
    private readonly Image _image;

    public Avatar()
    {
        _initials = new Label
        {
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0B4D2C")
        };
        _image = new Image { Aspect = Aspect.AspectFill, IsVisible = false };
        var grid = new Grid();
        grid.Children.Add(_initials);
        grid.Children.Add(_image);
        _border = new Border
        {
            BackgroundColor = Color.FromArgb("#FFF1BF"), Stroke = Color.FromArgb("#F2B705"), StrokeThickness = 2,
            Padding = 0, Content = grid, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start
        };
        Content = _border;
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Start;
        Refresh();
    }

    public string PhotoPath { get => (string)GetValue(PhotoPathProperty); set => SetValue(PhotoPathProperty, value); }
    public string DisplayName { get => (string)GetValue(DisplayNameProperty); set => SetValue(DisplayNameProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    private void Refresh()
    {
        var size = Size;
        _border.WidthRequest = size;
        _border.HeightRequest = size;
        _border.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(size / 2) };
        _initials.FontSize = size * 0.38;
        _initials.Text = InitialsOf(DisplayName);

        var path = PhotoPath;
        var has = !string.IsNullOrEmpty(path) && File.Exists(path);
        _image.Source = has ? ImageSource.FromFile(path) : null;
        _image.IsVisible = has;
    }

    private static string InitialsOf(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        var first = char.ToUpperInvariant(parts[0][0]);
        return parts.Length == 1 ? first.ToString() : $"{first}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
