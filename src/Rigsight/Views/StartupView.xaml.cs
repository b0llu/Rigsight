using System.Windows.Controls;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class StartupView : UserControl
{
    private StartupViewModel? _vm;

    public StartupView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _vm = DataContext as StartupViewModel;
            if (_vm is not null) _vm.StartShown += OnStartShown;
        };
        Unloaded += (_, _) =>
        {
            if (_vm is not null) _vm.StartShown -= OnStartShown;
            _vm = null;
        };
    }

    // The amber line opened a start: the opened start comes into view under the chart.
    private void OnStartShown() => OpenedStart.BringIntoView();
}
