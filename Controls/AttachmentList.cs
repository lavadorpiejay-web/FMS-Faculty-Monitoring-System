using FacultyMonitoring.Models;
using FacultyMonitoring.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FacultyMonitoring.Controls;

/// <summary>A list of supporting documents. Tap one to open it in the phone's own viewer. Hidden when there are none.</summary>
public class AttachmentList : ContentView
{
    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(
        nameof(Items), typeof(IEnumerable<AttachmentLink>), typeof(AttachmentList), null,
        propertyChanged: (b, _, _) => ((AttachmentList)b).Rebuild());

    private readonly VerticalStackLayout _stack = new() { Spacing = 4 };

    public AttachmentList()
    {
        Content = _stack;
        IsVisible = false;
    }

    public IEnumerable<AttachmentLink>? Items
    {
        get => (IEnumerable<AttachmentLink>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    private void Rebuild()
    {
        _stack.Children.Clear();
        foreach (var item in Items ?? Enumerable.Empty<AttachmentLink>())
        {
            var label = new Label
            {
                Text = item.Label, FontSize = 13, TextColor = Color.FromArgb("#1B6B40"),
                TextDecorations = TextDecorations.Underline
            };
            var file = item.FileName;
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await OpenAsync(file);
            label.GestureRecognizers.Add(tap);
            _stack.Children.Add(label);
        }
        IsVisible = _stack.Children.Count > 0;
    }

    private static async Task OpenAsync(string file)
    {
        var service = IPlatformApplication.Current?.Services.GetService<AttachmentService>();
        if (service is null) return;
        var result = await service.OpenAsync(file);
        if (!result.Success && Shell.Current is not null)
            await Shell.Current.DisplayAlertAsync("Document", result.Message, "OK");
    }
}
