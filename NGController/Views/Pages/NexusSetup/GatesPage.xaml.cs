using NexusAPI.Messages;
using NGController.Configs;
using NGController.ViewModels.NexusSetup;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace NGController.Views.Pages.NexusSetup
{
    /// <summary>
    /// Interaction logic for ClusterSetup.xaml
    /// </summary>
    public partial class GatesPage : INavigableView<GatesViewModel>
    {
        public GatesViewModel ViewModel { get; }



        public GatesPage(GatesViewModel viewModel)
        {
            this.ViewModel = viewModel;
            this.DataContext = this;
            InitializeComponent();
            Loaded += (_, _) => ViewModel.Refresh();
        }

        private void GateView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GateSettingsBox == null)
                return;

            if (GateView.SelectedItem == null)
            {
                GateSettingsBox.Visibility = System.Windows.Visibility.Hidden;
            }
            else
            {
                GateSettingsBox.Visibility = System.Windows.Visibility.Visible;
            }


            foreach (var gate in ViewModel.Config.ConfiguredGates)
                gate.ShowNameEditor = false;

        }

        private void NewGate_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            ViewModel.SelectedGate = ViewModel.AddGate();
        }

        private void DeleteGate_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (ViewModel.SelectedGate == null)
                return;


            ViewModel.Config.ConfiguredGates.Remove(ViewModel.SelectedGate);
        }

        private void GateView_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ViewModel.SelectedGate == null)
                return;


            ViewModel.SelectedGate.ShowNameEditor = true;
        }



        private void EditNameBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (ViewModel.SelectedGate == null)
                return;

            if (e.Key == System.Windows.Input.Key.Enter)
            {
                ViewModel.SelectedGate.ShowNameEditor = false;
            }
        }

        private void UpdateGates_Click(object sender, RoutedEventArgs e)
        {
            GateUpdateMessage msg = new GateUpdateMessage();
            msg.allGates = ViewModel.Config.ConfiguredGates.Select(x => x.Serializable).ToArray();
            msg.Publish(NexusAPI.Structures.MessageType.GateSync);
        }
    }
}
