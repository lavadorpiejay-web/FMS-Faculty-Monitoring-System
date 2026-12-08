namespace FacultyMonitoring.Controls;

/// <summary>A caption above a bordered date picker. Bind Value two-way (a plain DateTime).</summary>
public class DateField : VerticalStackLayout
{
    public static readonly BindableProperty CaptionProperty = BindableProperty.Create(
        nameof(Caption), typeof(string), typeof(DateField), "",
        propertyChanged: (b, _, n) => ((DateField)b)._caption.Text = (string)n);

    public static readonly BindableProperty ValueProperty = BindableProperty.Create(
        nameof(Value), typeof(DateTime), typeof(DateField), DateTime.Today, BindingMode.TwoWay,
        propertyChanged: (b, _, n) => ((DateField)b).Show((DateTime)n));

    private readonly Label _caption;
    private readonly DatePicker _picker;

    public DateField()
    {
        Spacing = 4;
        _caption = new Label { FontSize = 13, FontFamily = "OpenSansSemibold", TextColor = Color.FromArgb("#0B4D2C") };
        // Explicit colours and height, like LabeledPicker: without a TextColor the picked date was invisible (platform default is white in dark mode).
        _picker = new DatePicker
        {
            Format = "ddd, MMM d, yyyy", TextColor = Color.FromArgb("#16221B"), BackgroundColor = Colors.Transparent,
            FontSize = 15, HeightRequest = 48
        };
        _picker.Date = DateTime.Today;
        // Convert.ToDateTime copes with DateTime and DateTime? alike (the picker's property type differs between MAUI versions).
        _picker.DateSelected += (_, e) =>
        {
            var picked = Convert.ToDateTime((object?)e.NewDate);
            if (picked != DateTime.MinValue && picked.Date != Value.Date) Value = picked.Date;
        };
        var border = new Border
        {
            Stroke = Color.FromArgb("#DCE3DE"),
            Padding = new Thickness(12, 0),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(10) },
            Content = _picker
        };
        Children.Add(_caption);
        Children.Add(border);
    }

    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public DateTime Value { get => (DateTime)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    private void Show(DateTime d)
    {
        if (Convert.ToDateTime((object?)_picker.Date).Date != d.Date) _picker.Date = d;
    }
}
