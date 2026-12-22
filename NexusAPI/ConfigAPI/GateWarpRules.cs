using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusAPI.ConfigAPI
{
    /// <summary>
    /// Rules that keep gates and warps of different clusters apart. Clusters can use the same coordinates and names.
    /// </summary>
    public static class GateWarpRules
    {
        /// <summary>
        /// Which end of the gate a position on the given server enters: 1, 2, or 0 for neither. An end only counts on
        /// its own server, because another cluster can use the same coordinates.
        /// </summary>
        public static int GetEntrance(GateData gate, byte serverID, double x, double y, double z)
        {
            if (gate.Gate1ServerID == serverID && IsInside(gate.VP1x, gate.VP1y, gate.VP1z, gate.DetectionRadius1, x, y, z))
                return 1;

            if (!gate.OneWay && gate.Gate2ServerID == serverID && IsInside(gate.VP2x, gate.VP2y, gate.VP2z, gate.DetectionRadius2, x, y, z))
                return 2;

            return 0;
        }

        private static bool IsInside(double gateX, double gateY, double gateZ, double radius, double x, double y, double z)
        {
            double dx = gateX - x, dy = gateY - y, dz = gateZ - z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) < radius;
        }

        /// <summary>
        /// The enabled warps that players on the given server can use: those that lead to a server in its sync group.
        /// This server's cluster comes first, so its warp wins when two clusters in a group use the same name.
        /// </summary>
        public static List<WarpData> GetUsableWarps(IEnumerable<WarpData> warps, ServerData thisServer, IEnumerable<ServerData> servers, IEnumerable<ClusterData> clusters)
        {
            if (thisServer == null)
                return new List<WarpData>();

            byte thisGroup = SyncGroups.GetGroup(thisServer, clusters);
            Dictionary<byte, ServerData> reachable = new Dictionary<byte, ServerData>();
            foreach (ServerData server in servers)
            {
                if (SyncGroups.GetGroup(server, clusters) == thisGroup)
                    reachable[server.ServerID] = server;
            }

            return warps.Where(x => x.IsEnabled && reachable.ContainsKey(x.ServerID))
                .OrderByDescending(x => reachable[x.ServerID].OnClusterID == thisServer.OnClusterID)
                .ToList();
        }
    }
}
