using CommunityToolkit.Mvvm.ComponentModel;
using NGController.Configs;
using NGController.Models;
using NGController.Services;
using NexusAPI.ConfigAPI;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;

namespace NGController.ViewModels.NexusSetup
{
    public partial class WarpsViewModel : ObservableObject
    {
        public BaseConfig Config { get; }

        /// <summary>The warps that lead to the chosen cluster.</summary>
        public ICollectionView Warps { get; }

        [ObservableProperty]
        private WarpData selectedWarp = null;

        [ObservableProperty]
        private ICollectionView _places;

        [ObservableProperty]
        private List<ClusterFilter> _clusterFilters;

        [ObservableProperty]
        private ClusterFilter _selectedCluster;

        public WarpsViewModel(ControllerConfigService configService)
        {
            Config = configService.MainConfigs;
            Warps = new ListCollectionView(Config.ConfiguredWarps) { Filter = x => IsShown((WarpData)x) };
            Refresh();
        }

        /// <summary>
        /// Reloads clusters, sectors and servers, which are edited on other pages.
        /// </summary>
        public void Refresh()
        {
            // The server box would clear the selected warp's server while its list is replaced
            WarpData selected = SelectedWarp;
            SelectedWarp = null;

            ListCollectionView places = new ListCollectionView(ServerPlace.GetAll(Config));
            places.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ServerPlace.ClusterName)));
            Places = places;

            int? cluster = SelectedCluster?.ClusterID;
            ClusterFilters = ClusterFilter.GetAll(Config);
            SelectedCluster = ClusterFilters.FirstOrDefault(x => x.ClusterID == cluster) ?? ClusterFilters[0];
            Warps.Refresh();

            SelectedWarp = selected != null && Warps.Contains(selected) ? selected : null;
        }

        /// <summary>Adds a warp that starts on the chosen cluster's first server.</summary>
        public WarpData AddWarp()
        {
            WarpData warp = new WarpData
            {
                WarpID = Guid.NewGuid().ToString(),
                WarpName = "New Warp",
                CreatedTicks = DateTime.UtcNow.Ticks,
                LastModifiedTicks = DateTime.UtcNow.Ticks,
                CreatedBy = Environment.UserName,
                IsEnabled = true
            };

            byte[] servers = SelectedCluster.GetServers(Config);
            if (servers.Length > 0)
                warp.ServerID = servers[0];

            Config.ConfiguredWarps.Add(warp);
            return warp;
        }

        private bool IsShown(WarpData warp)
        {
            return SelectedCluster == null || SelectedCluster.Includes(Config, warp.ServerID);
        }

        partial void OnSelectedClusterChanged(ClusterFilter value)
        {
            Warps.Refresh();
        }
    }
}
