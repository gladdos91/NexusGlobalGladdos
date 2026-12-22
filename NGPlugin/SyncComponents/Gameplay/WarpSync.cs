using NexusAPI.ConfigAPI;
using NexusAPI.Messages;
using NexusAPI.Networking;
using NexusAPI.Structures;
using NGPlugin.BoundarySystem;
using NGPlugin.Config;
using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using VRageMath;

namespace NGPlugin.SyncComponents.Gameplay
{
    public class WarpSync : SyncBase
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();
        
        private static Dictionary<string, WarpData> _cachedWarps = new Dictionary<string, WarpData>();
        private static Dictionary<ulong, DateTime> _playerCooldowns = new Dictionary<ulong, DateTime>();

        public override void Started()
        {
            NetSubscriber.TrySubscribe(MessageType.WarpMessage, OnWarpSync);
            Log.Info("Warp system initialized");
        }

        public override void Stop()
        {
            base.Stop();
        }

        /// <summary>
        /// Setup warps from initial config - called on plugin startup
        /// </summary>
        public static void SetupWarps(IEnumerable<WarpData> warps)
        {
            _cachedWarps.Clear();
            foreach (var warp in warps)
            {
                _cachedWarps[warp.WarpID] = warp;
            }
            Log.Info($"Received {_cachedWarps.Count} warps from controller", Brushes.Coral);
        }

        private static void OnWarpSync(Msg msg)
        {
            try
            {
                if (!msg.GetMessage(out WarpMessage warpMsg))
                    return;

                _cachedWarps.Clear();
                foreach (var warp in warpMsg.AllWarps)
                {
                    _cachedWarps[warp.WarpID] = warp;
                }

                Log.Info($"Received {_cachedWarps.Count} warps from controller", Brushes.Coral);
            }
            catch (Exception ex)
            {
                Log.Error($"Error processing warp sync: {ex.Message}");
            }
        }

        /// <summary>
        /// Get the warps players on this server can use. Warps of other sync groups are left out.
        /// </summary>
        public static WarpData[] GetAllWarps()
        {
            return GateWarpRules.GetUsableWarps(_cachedWarps.Values, RegionHandler.ThisServer?.GetData(),
                ControllerConfig.serverAPIs.Select(x => x.GetData()), ControllerConfig.clusterAPIs.Select(x => x.GetData())).ToArray();
        }

        /// <summary>
        /// Get a warp players on this server can use by name. This cluster's warp wins over others with the same name.
        /// </summary>
        public static WarpData GetWarp(string warpName)
        {
            return GetAllWarps().FirstOrDefault(w => string.Equals(w.WarpName, warpName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Get warp by ID
        /// </summary>
        public static WarpData GetWarpByID(string warpID)
        {
            return _cachedWarps.ContainsKey(warpID) ? _cachedWarps[warpID] : null;
        }

        /// <summary>
        /// Check if player can warp (cooldown & permissions)
        /// </summary>
        public static bool CanPlayerWarp(ulong steamID, WarpData warp, out string reason)
        {
            reason = "";

            // Check if warp is enabled
            if (!warp.IsEnabled)
            {
                reason = "Warp is disabled";
                return false;
            }

            // Check permissions
            if (warp.RequiresPermission)
            {
                // TODO: Integrate with faction/admin systems
                reason = "Insufficient permissions";
                return false;
            }

            // Check cooldown
            if (warp.CooldownSeconds > 0)
            {
                if (_playerCooldowns.TryGetValue(steamID, out DateTime lastWarp))
                {
                    double secondsSinceLastWarp = (DateTime.UtcNow - lastWarp).TotalSeconds;
                    if (secondsSinceLastWarp < warp.CooldownSeconds)
                    {
                        int secondsRemaining = warp.CooldownSeconds - (int)secondsSinceLastWarp;
                        reason = $"Warp cooldown active. Wait {secondsRemaining} seconds";
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Execute warp on player's character
        /// </summary>
        public static bool ExecuteWarp(Sandbox.Game.Entities.Character.MyCharacter character, WarpData warp, out string reason)
        {
            reason = "";

            try
            {
                if (character == null)
                {
                    reason = "Character not found";
                    return false;
                }

                Vector3D warpPosition = new Vector3D(warp.PositionX, warp.PositionY, warp.PositionZ);

                // Use character transport system for both same-server and cross-server warps
                if (!RegionHandler.TryGetServer(warp.ServerID, out ServerAPI targetServer))
                {
                    reason = "Target server not found";
                    return false;
                }

                // Warps carry the character's inventory, so they cannot leave the sync group
                if (!RegionHandler.IsInThisSyncGroup(targetServer))
                {
                    reason = $"{targetServer.Name} does not share characters with this server";
                    return false;
                }

                CharacterTransportMessage.SendCharacterToServer(character, targetServer, warpPosition);

                // Update cooldown
                _playerCooldowns[character.ControlSteamId] = DateTime.UtcNow;

                Log.Info($"Player {character.DisplayName} warped to {warp.WarpName} on server {warp.ServerID}");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to execute warp: {ex.Message}");
                reason = "Warp failed. Check logs for details";
                return false;
            }
        }
    }
}
