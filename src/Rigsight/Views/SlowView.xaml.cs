using System.Windows;
using System.Windows.Controls;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class SlowView : UserControl
{
    private TimelineViewModel? _vm;

    public SlowView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_vm is not null || DataContext is not TimelineViewModel vm) return;
            _vm = vm;
            vm.SlowOpened += ToTop;
        };
        Unloaded += (_, _) =>
        {
            if (_vm is null) return;
            _vm.SlowOpened -= ToTop;
            _vm = null;
        };
    }

    private void ToTop() => Scroller.ScrollToTop();
}
