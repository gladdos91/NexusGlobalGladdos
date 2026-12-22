using NexusAPI.Messages;
using NGController.ViewModels.NexusSetup;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace NGController.Views.Pages.NexusSetup
{
    /// <summary>
    /// Interaction logic for WarpsPage.xaml
    /// </summary>
    public partial class WarpsPage : INavigableView<WarpsViewModel>
    {
        public WarpsViewModel ViewModel { get; }

        public WarpsPage(WarpsViewModel viewModel)
        {
            this.ViewModel = viewModel;
            this.DataContext = this;
            InitializeComponent();
            Loaded += (_, _) => ViewModel.Refresh();
        }

        private void WarpView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (WarpSettingsBox == null)
                return;

            if (WarpView.SelectedItem == null)
            {
                WarpSettingsBox.Visibility = Visibility.Hidden;
            }
            else
            {
                WarpSettingsBox.Visibility = Visibility.Visible;
            }
        }

        private void NewWarp_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.SelectedWarp = ViewModel.AddWarp();
        }

        private void DeleteWarp_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.SelectedWarp == null)
                return;

            ViewModel.Config.ConfiguredWarps.Remove(ViewModel.SelectedWarp);
        }

        private void WarpView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ViewModel.SelectedWarp == null)
                return;
        }

        private void EditNameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (ViewModel.SelectedWarp == null)
                return;

            if (e.Key == Key.Enter)
            {
                (sender as System.Windows.Controls.TextBox)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
        }

        private void UpdateWarps_Click(object sender, RoutedEventArgs e)
        {
            WarpMessage msg = new WarpMessage
            {
                AllWarps = ViewModel.Config.ConfiguredWarps.ToArray(),
                ActionType = "sync"
            };
            msg.Publish(NexusAPI.Structures.MessageType.WarpMessage);
            UpdateMsg.Text = "Warps synced to all servers!";
        }
    }
}
