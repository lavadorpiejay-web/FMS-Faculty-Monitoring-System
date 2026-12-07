using FacultyMonitoring.ViewModels;

namespace FacultyMonitoring.Views;

public partial class MyAttendancePage : ContentPage
{
    private readonly MyAttendanceViewModel _vm;

    public MyAttendancePage(MyAttendanceViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.LoadAsync();
    }
}
