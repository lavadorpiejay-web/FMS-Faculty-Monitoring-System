using FacultyMonitoring.ViewModels;

namespace FacultyMonitoring.Views;

public partial class UnitAttendancePage : ContentPage
{
    private readonly UnitAttendanceViewModel _vm;

    public UnitAttendancePage(UnitAttendanceViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.LoadAsync();
    }

    private async void OnOpenReports(object? sender, EventArgs e) => await Shell.Current.GoToAsync("Reports");
}
