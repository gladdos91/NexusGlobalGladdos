using NGController.Configs;
using System.Collections.Generic;
using System.Linq;

namespace NGController.Models
{
    /// <summary>
    /// A server as shown on the gate and warp pages: by cluster and sector, since clusters can use the same names.
    /// </summary>
    public class ServerPlace
    {
        public const string NoCluster = "Not on a cluster";

        public byte ServerID { get; private set; }
        public string ClusterName { get; private set; }
        public string Name { get; private set; }

        /// <summary>Every server, ordered by cluster. Servers that are not on a cluster come last.</summary>
        public static List<ServerPlace> GetAll(BaseConfig config)
        {
            return config.ConfiguredServers
                .OrderBy(x => x.OnClusterID == 0).ThenBy(x => x.OnClusterID).ThenBy(x => x.ServerID)
                .Select(x => Create(config, x)).ToList();
        }

        public static string Describe(BaseConfig config, byte serverID)
        {
            Server server = config.ConfiguredServers.FirstOrDefault(x => x.ServerID == serverID);
            if (server == null)
                return "No server selected";

            ServerPlace place = Create(config, server);
            return server.OnClusterID == 0 ? place.Name : $"{place.ClusterName}: {place.Name}";
        }

        private static ServerPlace Create(BaseConfig config, Server server)
        {
            string[] sectors = config.ConfiguredSectors.Where(x => x.OnServerID == server.ServerID).Select(x => x.SectorName).ToArray();

            return new ServerPlace
            {
                ServerID = server.ServerID,
                ClusterName = server.OnClusterID == 0 ? NoCluster
                    : config.ConfiguredClusters.FirstOrDefault(x => x.ClusterID == server.OnClusterID)?.ClusterName ?? $"Cluster {server.OnClusterID}",
                Name = sectors.Length == 0 ? server.Name : $"{string.Join(", ", sectors)} ({server.Name})",
            };
        }
    }
}
