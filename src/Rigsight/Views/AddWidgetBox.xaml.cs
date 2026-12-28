using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Rigsight.Views;

/// <summary>Add widget, over the Widgets page (see WidgetsViewModel.AddListOpen): it opens with its search ready to type in.</summary>
public partial class AddWidgetBox : UserControl
{
    public AddWidgetBox()
    {
        InitializeComponent();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => Keyboard.Focus(AddSearch), DispatcherPriority.Input);
    }
}
