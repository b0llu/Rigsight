using System.Windows.Controls;

namespace Rigsight.Views;

/// <summary>The second GPU's part of CPU &amp; GPU (1.24): live only. Its DataContext is a <see cref="ViewModels.PartViewModel"/> with GpuIndex 1.</summary>
public partial class SecondGpuView : UserControl
{
    public SecondGpuView() => InitializeComponent();
}
