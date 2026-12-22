using NGController.Configs;
using System.Collections.Generic;
using System.Linq;

namespace NGController.Models
{
    /// <summary>
    /// A choice in the cluster box on the gate and warp pages. No cluster ID shows everything, 0 the servers that are
    /// not on a cluster.
    /// </summary>
    public class ClusterFilter
    {
        public string Name { get; }
        public int? ClusterID { get; }

        private ClusterFilter(string name, int? clusterID)
        {
            Name = name;
            ClusterID = clusterID;
        }

        public static List<ClusterFilter> GetAll(BaseConfig config)
        {
            List<ClusterFilter> filters = new List<ClusterFilter> { new ClusterFilter("All clusters", null) };
            filters.AddRange(config.ConfiguredClusters.OrderBy(x => x.ClusterID).Select(x => new ClusterFilter(x.ClusterName, x.ClusterID)));
            filters.Add(new ClusterFilter(ServerPlace.NoCluster, 0));
            return filters;
        }

        public bool Includes(BaseConfig config, byte serverID)
        {
            return ClusterID == null || config.ConfiguredServers.Any(x => x.ServerID == serverID && x.OnClusterID == ClusterID);
        }

        /// <summary>The servers of the chosen cluster, or none when everything is shown.</summary>
        public byte[] GetServers(BaseConfig config)
        {
            if (ClusterID == null)
                return new byte[0];

            return config.ConfiguredServers.Where(x => x.OnClusterID == ClusterID).Select(x => x.ServerID).OrderBy(x => x).ToArray();
        }
    }
}
