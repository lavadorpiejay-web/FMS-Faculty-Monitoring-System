using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.Views;

/// <summary>IMS Personnel: manage core classroom records by building and floor.</summary>
public sealed class ClassroomsPage : ContentPage
{
    private readonly ClassroomService _service;
    private readonly Picker _building = new() { Title = "Building" }, _floor = new() { Title = "Floor" };
    private readonly Entry _roomNo = new() { Placeholder = "New room name or number" };
    private readonly Label _message = new();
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
            Content = new VerticalStackLayout { Padding = 16, Spacing = 8, Children = { _building, _floor, _roomNo, add, _message, _list } }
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
            _list.Add(new HorizontalStackLayout { Spacing = 8, Children = { new Label { Text = room.RoomNo, VerticalOptions = LayoutOptions.Center, WidthRequest = 120 }, rename, remove } });
        }
    }
}
