using System.Windows;
using System.Windows.Controls;
using PandaPad.ViewModels;

namespace PandaPad.Views
{
    public partial class LightingPanel : UserControl
    {
        public LightingPanel()
        {
            InitializeComponent();
        }

        private async void TryLight_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm)
                await vm.PreviewLightingAsync(vm.LightingMode);
        }
    }
}
