using System.Globalization;

namespace FacultyMonitoring.Controls;

/// <summary>A month calendar. Tap days to choose them: Selected is a comma separated list of yyyy-MM-dd, MaxCount how many can be chosen.</summary>
public class CalendarPicker : VerticalStackLayout
{
    public static readonly BindableProperty CaptionProperty = BindableProperty.Create(nameof(Caption), typeof(string), typeof(CalendarPicker), "",
        propertyChanged: (b, _, n) => ((CalendarPicker)b)._caption.Text = (string)n);
    public static readonly BindableProperty SelectedProperty = BindableProperty.Create(nameof(Selected), typeof(string), typeof(CalendarPicker), "",
        BindingMode.TwoWay, propertyChanged: (b, _, _) => ((CalendarPicker)b).Render());
    public static readonly BindableProperty MaxCountProperty = BindableProperty.Create(nameof(MaxCount), typeof(int), typeof(CalendarPicker), 1,
        propertyChanged: (b, _, _) => ((CalendarPicker)b).Trim());

    public static readonly BindableProperty AllowPastProperty = BindableProperty.Create(nameof(AllowPast), typeof(bool), typeof(CalendarPicker), false,
        propertyChanged: (b, _, _) => ((CalendarPicker)b).Render());

    private readonly Label _caption = new() { FontSize = 13, FontFamily = "OpenSansSemibold", TextColor = Color.FromArgb("#0B4D2C") };
    private readonly Label _month = new() { FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Label _summary = new() { FontSize = 12, TextColor = Color.FromArgb("#5C6B62") };
    private readonly Grid _grid = new() { ColumnSpacing = 2, RowSpacing = 2 };
    private DateTime _shown = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public string Selected { get => (string)GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public bool AllowPast { get => (bool)GetValue(AllowPastProperty); set => SetValue(AllowPastProperty, value); }
    public int MaxCount { get => (int)GetValue(MaxCountProperty); set => SetValue(MaxCountProperty, value); }

    public CalendarPicker()
    {
        Spacing = 4;
        for (var c = 0; c < 7; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var prev = new Button { Text = "◀", WidthRequest = 48, HeightRequest = 40, Padding = 0 };
        var next = new Button { Text = "▶", WidthRequest = 48, HeightRequest = 40, Padding = 0 };
        prev.Clicked += (_, _) => { _shown = _shown.AddMonths(-1); Render(); };
        next.Clicked += (_, _) => { _shown = _shown.AddMonths(1); Render(); };
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        header.Add(prev, 0, 0); header.Add(_month, 1, 0); header.Add(next, 2, 0);
        Add(_caption); Add(header); Add(_grid); Add(_summary);
        Render();
    }

    private List<string> Current() => (Selected ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private void Trim()
    {
        var list = Current();
        if (list.Count > MaxCount) Selected = string.Join(",", list.Skip(list.Count - MaxCount));
        else Render();
    }

    private void Render()
    {
        _grid.Children.Clear();
        _grid.RowDefinitions.Clear();
        _month.Text = _shown.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        var chosen = Current();
        _summary.Text = $"Tap {MaxCount} date{(MaxCount == 1 ? "" : "s")}. Chosen: " + (chosen.Count == 0 ? "none" : string.Join(", ", chosen.Select(d => DateTime.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("ddd MMM d", CultureInfo.InvariantCulture))));
        var names = new[] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var c = 0; c < 7; c++) _grid.Add(new Label { Text = names[c], FontSize = 11, HorizontalTextAlignment = TextAlignment.Center, TextColor = Color.FromArgb("#5C6B62") }, c, 0);

        var offset = (int)_shown.DayOfWeek;
        var days = DateTime.DaysInMonth(_shown.Year, _shown.Month);
        for (var d = 1; d <= days; d++)
        {
            var date = new DateTime(_shown.Year, _shown.Month, d);
            var slot = offset + d - 1;
            var row = slot / 7 + 1;
            while (_grid.RowDefinitions.Count <= row) _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var on = chosen.Contains(text);
            var past = !AllowPast && date < DateTime.Today;
            var b = new Button
            {
                Text = d.ToString(), FontSize = 13, Padding = 0, HeightRequest = 40, CornerRadius = 8, IsEnabled = !past,
                BackgroundColor = on ? Color.FromArgb("#0B4D2C") : Colors.Transparent,
                TextColor = on ? Colors.White : past ? Color.FromArgb("#B5BDB8") : Color.FromArgb("#16221B")
            };
            b.Clicked += (_, _) =>
            {
                var list = Current();
                if (!list.Remove(text))
                {
                    list.Add(text);
                    while (list.Count > MaxCount) list.RemoveAt(0);   // the oldest tap makes room for the new one
                }
                Selected = string.Join(",", list.OrderBy(x => x, StringComparer.Ordinal));
            };
            _grid.Add(b, slot % 7, row);
        }
    }
}
