using CommunityToolkit.Mvvm.ComponentModel;
using NexusAPI.ConfigAPI;
using NGController.Configs;
using NGController.Models;
using NGController.Services;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;

namespace NGController.ViewModels.NexusSetup
{
    public partial class GatesViewModel : ObservableObject
    {
        public BaseConfig Config { get; }

        public GatesViewModel(ControllerConfigService configService, ScriptService scripts)
        {
            scriptService = scripts.Configs;
            Config = configService.MainConfigs;
            Gates = new ListCollectionView(Config.ConfiguredGates) { Filter = x => IsShown((Gate)x) };
            Refresh();
        }

        public ScriptsConfig scriptService { get; }

        /// <summary>The gates with an end in the chosen cluster.</summary>
        public ICollectionView Gates { get; }

        [ObservableProperty]
        public Gate _selectedGate = null;

        [ObservableProperty]
        private ICollectionView _places;

        [ObservableProperty]
        private List<ClusterFilter> _clusterFilters;

        [ObservableProperty]
        private ClusterFilter _selectedCluster;

        /// <summary>Set when ships cannot use the selected gate because its ends are in different sync groups.</summary>
        [ObservableProperty]
        private string _gateWarning = "";

        /// <summary>
        /// Reloads clusters, sectors and servers, which are edited on other pages.
        /// </summary>
        public void Refresh()
        {
            // The server boxes would clear the selected gate's servers while their list is replaced
            Gate selected = SelectedGate;
            SelectedGate = null;

            ListCollectionView places = new ListCollectionView(ServerPlace.GetAll(Config));
            places.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ServerPlace.ClusterName)));
            Places = places;

            int? cluster = SelectedCluster?.ClusterID;
            ClusterFilters = ClusterFilter.GetAll(Config);
            SelectedCluster = ClusterFilters.FirstOrDefault(x => x.ClusterID == cluster) ?? ClusterFilters[0];
            Gates.Refresh();

            SelectedGate = selected != null && Gates.Contains(selected) ? selected : null;
        }

        /// <summary>Adds a gate that starts on the chosen cluster's first two servers.</summary>
        public Gate AddGate()
        {
            Gate gate = new Gate();
            byte[] servers = SelectedCluster.GetServers(Config);
            if (servers.Length > 0)
            {
                gate.Gate1ServerID = servers[0];
                gate.Gate2ServerID = servers[servers.Length > 1 ? 1 : 0];
            }

            Config.ConfiguredGates.Add(gate);
            return gate;
        }

        private bool IsShown(Gate gate)
        {
            return SelectedCluster == null || SelectedCluster.Includes(Config, gate.Gate1ServerID) || SelectedCluster.Includes(Config, gate.Gate2ServerID);
        }

        partial void OnSelectedClusterChanged(ClusterFilter value)
        {
            Gates.Refresh();
        }

        partial void OnSelectedGateChanged(Gate oldValue, Gate newValue)
        {
            if (oldValue != null)
                oldValue.PropertyChanged -= SelectedGate_PropertyChanged;

            if (newValue != null)
                newValue.PropertyChanged += SelectedGate_PropertyChanged;

            UpdateWarning();
        }

        private void SelectedGate_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Gate.Gate1ServerID) || e.PropertyName == nameof(Gate.Gate2ServerID))
                UpdateWarning();
        }

        private void UpdateWarning()
        {
            Server first = Config.ConfiguredServers.FirstOrDefault(x => x.ServerID == SelectedGate?.Gate1ServerID);
            Server second = Config.ConfiguredServers.FirstOrDefault(x => x.ServerID == SelectedGate?.Gate2ServerID);
            ClusterData[] clusters = Config.ConfiguredClusters.Select(x => x.Serializable).ToArray();

            bool blocked = first != null && second != null
                && SyncGroups.GetGroup(first.Serializable, clusters) != SyncGroups.GetGroup(second.Serializable, clusters);

            GateWarning = blocked ? "These servers are in different sync groups, so ships can't use this gate." : "";
        }
    }
}
