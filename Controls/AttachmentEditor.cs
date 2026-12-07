using System.Collections.Specialized;
using System.Windows.Input;
using FacultyMonitoring.Models;

namespace FacultyMonitoring.Controls;

/// <summary>
/// The "Supporting documents" part of a form: the documents attached so far (each with Remove) and an Attach button.
/// Bind Items to the draft's collection and the two commands to the page's view model.
/// </summary>
public class AttachmentEditor : VerticalStackLayout
{
    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(
        nameof(Items), typeof(IEnumerable<AttachmentLink>), typeof(AttachmentEditor), null,
        propertyChanged: (b, o, n) => ((AttachmentEditor)b).OnItemsChanged(o as IEnumerable<AttachmentLink>, n as IEnumerable<AttachmentLink>));

    public static readonly BindableProperty AttachCommandProperty = BindableProperty.Create(
        nameof(AttachCommand), typeof(ICommand), typeof(AttachmentEditor), null);

    public static readonly BindableProperty RemoveCommandProperty = BindableProperty.Create(
        nameof(RemoveCommand), typeof(ICommand), typeof(AttachmentEditor), null);

    private readonly VerticalStackLayout _list = new() { Spacing = 6 };
    private readonly Button _attach;

    public AttachmentEditor()
    {
        Spacing = 8;
        Children.Add(new Label
        {
            Text = "Supporting documents (optional): a letter, certificate or photo. Up to 5 files, 10 MB each.",
            FontSize = 13, TextColor = Color.FromArgb("#5C6B62")
        });
        Children.Add(_list);
        _attach = new Button { Text = "Attach a document or photo", HeightRequest = 44, FontSize = 14 };
        if (Application.Current?.Resources.TryGetValue("OutlineButton", out var style) == true && style is Style outline)
            _attach.Style = outline;
        _attach.Clicked += (_, _) =>
        {
            var command = AttachCommand;
            if (command?.CanExecute(null) == true) command.Execute(null);
        };
        Children.Add(_attach);
    }

    public IEnumerable<AttachmentLink>? Items
    {
        get => (IEnumerable<AttachmentLink>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public ICommand? AttachCommand
    {
        get => (ICommand?)GetValue(AttachCommandProperty);
        set => SetValue(AttachCommandProperty, value);
    }

    public ICommand? RemoveCommand
    {
        get => (ICommand?)GetValue(RemoveCommandProperty);
        set => SetValue(RemoveCommandProperty, value);
    }

    private void OnItemsChanged(IEnumerable<AttachmentLink>? oldValue, IEnumerable<AttachmentLink>? newValue)
    {
        if (oldValue is INotifyCollectionChanged oldNotify) oldNotify.CollectionChanged -= OnCollectionChanged;
        if (newValue is INotifyCollectionChanged newNotify) newNotify.CollectionChanged += OnCollectionChanged;
        Rebuild();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        _list.Children.Clear();
        foreach (var item in Items ?? Enumerable.Empty<AttachmentLink>())
        {
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
            row.Add(new Label { Text = item.Label, FontSize = 13, VerticalOptions = LayoutOptions.Center }, 0, 0);
            var remove = new Button { Text = "Remove", FontSize = 12, HeightRequest = 34, BackgroundColor = Colors.Transparent, TextColor = Color.FromArgb("#B3261E") };
            var link = item;
            remove.Clicked += (_, _) =>
            {
                var command = RemoveCommand;
                if (command?.CanExecute(link) == true) command.Execute(link);
            };
            row.Add(remove, 1, 0);
            _list.Children.Add(row);
        }
    }
}
