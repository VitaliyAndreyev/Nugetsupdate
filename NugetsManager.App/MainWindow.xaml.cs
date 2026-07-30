using NugetsManager.App.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace NugetsManager.App;

public partial class MainWindow : Window
{
  public MainWindow()
  {
    InitializeComponent();
    DataContext = new MainViewModel();
  }

  private void NuGetSources_Click(object sender, RoutedEventArgs e)
  {
    var window = new NuGetSourcesWindow
    {
      Owner = this,
      DataContext = DataContext
    };
    window.ShowDialog();
  }

  private void PackageTargets_Click(object sender, RoutedEventArgs e)
  {
    var window = new PackageTargetsWindow
    {
      Owner = this,
      DataContext = DataContext
    };
    window.ShowDialog();
  }

  private void WorkflowLog_ScrollChanged(object sender, ScrollChangedEventArgs e)
  {
    if (sender is not ListBox listBox)
    {
      return;
    }

    if (e.ExtentHeightChange != 0 && listBox.Items.Count > 0)
    {
      listBox.ScrollIntoView(listBox.Items[listBox.Items.Count - 1]);
    }
  }

}
