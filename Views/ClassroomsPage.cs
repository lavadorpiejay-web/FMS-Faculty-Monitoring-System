using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.Views;

/// <summary>IMS Personnel: manage core classroom records by building and floor.</summary>
public sealed class ClassroomsPage : ContentPage
{
    private readonly ClassroomService _service;
    private static readonly Color Ink = Color.FromArgb("#16221B");
    private static readonly Color Mute = Color.FromArgb("#8FA096");
    private static readonly Color Green = Color.FromArgb("#0B4D2C");
    private readonly Picker _building = new() { Title = "Choose a building", TextColor = Ink, TitleColor = Mute };
    private readonly Picker _floor = new() { Title = "Choose a floor", TextColor = Ink, TitleColor = Mute };
    private readonly Entry _roomNo = new() { Placeholder = "New room name or number", TextColor = Ink, PlaceholderColor = Mute };
    private readonly Label _message = new() { TextColor = Ink };

    private static View Field(string caption, View control) => new VerticalStackLayout
    {
        Spacing = 4,
        Children =
        {
            new Label { Text = caption, FontSize = 13, FontFamily = "OpenSansSemibold", TextColor = Green },
            new Border
            {
                Stroke = Color.FromArgb("#DCE3DE"), Padding = new Thickness(12, 0),
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(10) }, Content = control
            }
        }
    };
    private readonly VerticalStackLayout _list = new() { Spacing = 6 };

    public ClassroomsPage(ClassroomService service)
    {
        _service = service;
        Title = "Manage classrooms";
        _building.ItemsSource = CampusLayout.MainCampus.Where(b => b.Enabled).Select(b => b.Code).ToList();
        _building.SelectedIndexChanged += (_, _) =>
        {
            var plan = CampusLayout.MainCampus.FirstOrDefault(b => b.Code == (string?)_building.SelectedItem);
            _floor.ItemsSource = plan?.Floors.Select(f => f.Floor).ToList();
            if (_floor.ItemsSource is { } && _floor.Items.Count > 0) _floor.SelectedIndex = 0;
        };
        _floor.SelectedIndexChanged += async (_, _) => await RefreshAsync();
        var add = new Button { Text = "Add classroom" };
        add.Clicked += async (_, _) =>
        {
            if (_building.SelectedItem is not string b || _floor.SelectedItem is not string f) { _message.Text = "Pick a building and floor first."; return; }
            var r = await _service.AddAsync(b, f, _roomNo.Text ?? "");
            _message.Text = r.Message;
            if (r.Success) _roomNo.Text = "";
            await RefreshAsync();
        };
        Content = new ScrollView
        {
            Content = new VerticalStackLayout { Padding = 16, Spacing = 8, Children = { Field("Building", _building), Field("Floor", _floor), Field("New classroom", _roomNo), add, _message, _list } }
        };
    }

    private async Task RefreshAsync()
    {
        _list.Clear();
        if (_building.SelectedItem is not string b || _floor.SelectedItem is not string f) return;
        foreach (var room in await _service.ListAsync(b, f))
        {
            var rename = new Button { Text = "Rename" };
            rename.Clicked += async (_, _) =>
            {
                var name = await DisplayPromptAsync("Rename classroom", "New room name or number", initialValue: room.RoomNo);
                if (name is null) return;
                _message.Text = (await _service.RenameAsync(room.Id, name)).Message;
                await RefreshAsync();
            };
            var remove = new Button { Text = "Remove" };
            remove.Clicked += async (_, _) =>
            {
                if (!await DisplayAlert("Remove classroom", $"Remove {room.RoomNo}?", "Remove", "Cancel")) return;
                _message.Text = (await _service.RemoveAsync(room.Id)).Message;
                await RefreshAsync();
            };
            _list.Add(new HorizontalStackLayout { Spacing = 8, Children = { new Label { Text = room.RoomNo, TextColor = Ink, VerticalOptions = LayoutOptions.Center, WidthRequest = 120 }, rename, remove } });
        }
    }
}
