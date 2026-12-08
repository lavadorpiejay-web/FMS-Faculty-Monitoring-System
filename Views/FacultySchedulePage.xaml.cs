using FacultyMonitoring.ViewModels;

namespace FacultyMonitoring.Views;

public partial class FacultySchedulePage : ContentPage
{
    private readonly FacultyScheduleViewModel _vm;

    public FacultySchedulePage(FacultyScheduleViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        // After a class is tapped in the timetable, bring the request form into view.
        _vm.ClassPicked += async () =>
        {
            await Task.Delay(150);   // let the form expand first
            await Scroller.ScrollToAsync(RequestCard);
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.LoadAsync();
    }
}
