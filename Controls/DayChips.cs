namespace FacultyMonitoring.Controls;

/// <summary>Tap weekdays like a calendar row. Selected is a comma separated list of day names; Available (optional) limits which days are shown.</summary>
public class DayChips : VerticalStackLayout
{
    public static readonly BindableProperty CaptionProperty = BindableProperty.Create(nameof(Caption), typeof(string), typeof(DayChips), "",
        propertyChanged: (b, _, n) => ((DayChips)b)._caption.Text = (string)n);
    public static readonly BindableProperty SelectedProperty = BindableProperty.Create(nameof(Selected), typeof(string), typeof(DayChips), "",
        BindingMode.TwoWay, propertyChanged: (b, _, _) => ((DayChips)b).Render());
    public static readonly BindableProperty AvailableProperty = BindableProperty.Create(nameof(Available), typeof(string), typeof(DayChips), "",
        propertyChanged: (b, _, _) => ((DayChips)b).Render());

    private static readonly DayOfWeek[] Days = { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday };
    private readonly Label _caption = new() { FontSize = 13, FontFamily = "OpenSansSemibold", TextColor = Color.FromArgb("#0B4D2C") };
    private readonly Grid _row = new() { ColumnSpacing = 4 };

    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public string Selected { get => (string)GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public string Available { get => (string)GetValue(AvailableProperty); set => SetValue(AvailableProperty, value); }

    public DayChips()
    {
        Spacing = 4;
        Add(_caption);
        Add(_row);
        Render();
    }

    private static HashSet<DayOfWeek> Parse(string? csv) => (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(n => Enum.TryParse<DayOfWeek>(n, out var d) ? d : (DayOfWeek?)null).Where(d => d is not null).Select(d => d!.Value).ToHashSet();

    private void Render()
    {
        _row.Children.Clear();
        _row.ColumnDefinitions.Clear();
        var on = Parse(Selected);
        var allowed = Parse(Available);
        var shown = Days.Where(d => allowed.Count == 0 || allowed.Contains(d)).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            _row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var day = shown[i];
            var chosen = on.Contains(day);
            var b = new Button
            {
                Text = day.ToString()[..3], FontSize = 12, Padding = 0, HeightRequest = 44, CornerRadius = 8, BorderWidth = 1,
                BorderColor = Color.FromArgb("#0B4D2C"),
                BackgroundColor = chosen ? Color.FromArgb("#0B4D2C") : Colors.Transparent,
                TextColor = chosen ? Colors.White : Color.FromArgb("#0B4D2C")
            };
            b.Clicked += (_, _) =>
            {
                var set = Parse(Selected);
                if (!set.Remove(day)) set.Add(day);
                Selected = string.Join(",", Days.Where(set.Contains));
            };
            _row.Add(b, i, 0);
        }
    }
}
