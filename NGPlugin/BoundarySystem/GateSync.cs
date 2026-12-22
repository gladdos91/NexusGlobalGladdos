using NexusAPI.ConfigAPI;
using NexusAPI.Messages;
using NexusAPI.Networking;
using NGPlugin.API;
using NGPlugin.Config;
using NGPlugin.Messages;
using NGPlugin.Scripts;
using NGPlugin.Utilities;
using NLog;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using Torch.Managers.PatchManager;
using VRageMath;
using static NGPlugin.Messages.GateVisualMessage;
using NGPlugin.SyncComponents.Players;
using NGPlugin.SyncComponents.Servers;

namespace NGPlugin.BoundarySystem
{
    public class GateSync : SyncBase
    {
        const ushort GateNetID = 2937;
        private static List<GateAPI> allGates = new List<GateAPI>();
        private static Logger Log = LogManager.GetCurrentClassLogger();


        private static List<GateVisual> allGateVisuals = new List<GateVisual>();
        public static List<GateAPI> OutboundGates = new List<GateAPI>();

        public override void Initialize()
        {
            PlayerEvents.joinCompleted += PlayerEvents_joinCompleted;
            GridTransportMessage.gridSpawned += GridTransportMessage_gridSpawned;
        }

        public override void Patch(PatchManager patcher)
        {
            NetSubscriber.TrySubscribe(NexusAPI.Structures.MessageType.GateSync, UpdateGateConfigs);
            base.Patch(patcher);
        }

        private void UpdateGateConfigs(Msg updateMsg)
        {
            if (!updateMsg.GetMessage<GateUpdateMessage>(out GateUpdateMessage msg))
                return;

            allGates = msg.allGates.Select(x => new GateAPI(x)).ToList();
            SetupGates(allGates);
        }

        private void GridTransportMessage_gridSpawned(object sender, IEnumerable<MyCubeGrid> e)
        {
            if (!(sender is GridTransportMessage msg))
                return;

            if (msg.TransferType != 2)
                return;


            GateAPI from = msg.InboundGate;
            if (from == null)
                return;

            OutboundScriptInvoke(e, from);
        }



        private void OutboundScriptInvoke(IEnumerable<MyCubeGrid> grids, GateAPI fromGate)
        {
            log.Info("Grid spawned from gate!");
            if (!string.IsNullOrEmpty(fromGate.GateScript))
            {
                if (!ScriptCompiler.TryGetScript(fromGate.GateScript, out CompiledScriptAPI script))
                {
                    Log.Error($"Failed to find a compiled script named {fromGate.GateScript}");
                    return;
                }


                script.CompiledObject.OutboundGate(grids, fromGate);
            }
        }



        private void PlayerEvents_joinCompleted(object sender, ulong e)
        {
            //No need to send gates to players
            if (allGateVisuals.Count == 0)
                return;

            if (!MySession.Static.Players.TryGetPlayerBySteamId(e, out MyPlayer p))
                log.Fatal("Failed to get MyPlayer!");



            Log.Info("Sending " + allGateVisuals.Count + " gates to " + e);

            // Send Client ALL data
            MyAPIGateway.Multiplayer.SendMessageTo(GateNetID, MyAPIGateway.Utilities.SerializeToBinary(new GateVisualMessage(allGateVisuals)), e, false);
        }

        public static void updateAllGates()
        {
            Log.Warn("Updating all gates and visuals!");
            MyAPIGateway.Multiplayer.SendMessageToOthers(GateNetID, MyAPIGateway.Utilities.SerializeToBinary(new GateVisualMessage(allGateVisuals)), false);
            SyncBase.GetSync<NexusServerAPI>().SendUpdatedData();
        }

        public static void SetupGates(List<GateAPI> gates)
        {
            allGates = gates;
            OutboundGates.Clear();
            allGateVisuals.Clear();

            Log.Info($"Received {gates.Count} gates from controller!", Brushes.Coral);
            foreach (GateAPI gate in allGates)
            {
                //Gate 2 will always be outbound

                if (gate.Gate1ServerID == RegionHandler.ThisServer.ServerID)
                {
                    OutboundGates.Add(gate);

                    if (!string.IsNullOrEmpty(gate.ParticleEffect1))
                        allGateVisuals.Add(new GateVisual(gate.VectorPosition1, gate.DirectionVector1, gate.ParticleEffect1, (float)gate.DetectionRadius1));
                }


                if (gate.Gate2ServerID == RegionHandler.ThisServer.ServerID)
                {
                    if (!gate.OneWay && !OutboundGates.Contains(gate))
                    {
                        //We dont want to add duplicate gates
                        OutboundGates.Add(gate);
                    }

                    if (!string.IsNullOrEmpty(gate.ParticleEffect2))
                        allGateVisuals.Add(new GateVisual(gate.VectorPosition2, gate.DirectionVector2, gate.ParticleEffect2, (float)gate.DetectionRadius2));
                }
            }

            if(MySession.Static != null && MyAPIGateway.Multiplayer != null)
                updateAllGates();

            
        }







        public static void GridScanned(MyCubeGrid BiggestGrid, List<MyCubeGrid> AllGrids)
        {
            Vector3D Pos = BiggestGrid.PositionComp.WorldAABB.Center;
            Vector3D SpawnPosition = Vector3D.Zero;


            foreach (GateAPI gate in OutboundGates)
            {
                int entrance = GateWarpRules.GetEntrance(gate.GetData(), RegionHandler.ThisServer.ServerID, Pos.X, Pos.Y, Pos.Z);
                if (entrance != 0)
                {
                    GateJump(BiggestGrid, AllGrids, gate, entrance == 1);
                    return;
                }
            }

            return;
        }

        private static bool GateJump(MyCubeGrid BiggestGrid, List<MyCubeGrid> AllGrids, GateAPI targetGate, bool enteringGate1 = true)
        {

            byte targetServer = 0;
            Vector3D spawnPos = Vector3D.Zero;
            if (enteringGate1)
            {
                targetServer = targetGate.Gate2ServerID;
                spawnPos = targetGate.VectorPosition2 + (Vector3D.Normalize(targetGate.DirectionVector2- targetGate.VectorPosition2) * (targetGate.GateSpawnDistance + targetGate.DetectionRadius2));
            }
            else
            {
                targetServer = targetGate.Gate1ServerID;
                spawnPos = targetGate.VectorPosition1 + (Vector3D.Normalize(targetGate.DirectionVector1 - targetGate.VectorPosition1) * (targetGate.GateSpawnDistance + targetGate.DetectionRadius1));
            }


            if (!string.IsNullOrEmpty(targetGate.GateScript))
            {
                if (!ScriptCompiler.TryGetScript(targetGate.GateScript, out CompiledScriptAPI script))
                {
                    Log.Error($"Failed to find a compiled script named {targetGate.GateScript}");
                    return false;
                }


                List<long> allPlayers = new List<long>();
             
                bool Allowed = script.CompiledObject.InboundGate(BiggestGrid, AllGrids, targetGate, allPlayers, ref spawnPos, ref targetServer);
                
                if(!Allowed)
                    return false;
                
            }

            if (!RegionHandler.TryGetServer(targetServer, out ServerAPI destination))
            {
                Log.Fatal($"Gate spawn failed to find a server of ID {targetServer}");
                return false;
            }

            //Grids cannot move between sync groups
            if (!RegionHandler.IsInThisSyncGroup(destination))
            {
                string[] Details = new string[] {
                    $"{destination.Name} does not share ships with this server"
                };

                foreach (var player in AllGrids.getSteamIdsInGrids())
                {
                    InfoProviderComponent.ProvideSectorInfo(player, "Unable to transfer!", Details);
                }

                Log.Info($"Gate transfer refused: server {destination.ServerID} is in another sync group");
                return false;
            }

            //If we are leaving to another server, check if we can actually join
            if (destination.ServerID != RegionHandler.ThisServer.ServerID)
            {
                List<ulong> Players = AllGrids.getSteamIdsInGrids();

                bool canJoin = true;
                string playerName;

                OnlineServerSync onlineSync = SyncBase.GetSync<OnlineServerSync>();
                if (!onlineSync.TryJoin(destination.ServerID, Players, out OnlineServerSync.FailedJoinMessage reason))
                {

                    string Title = "Unable to trasfer!";
                    string[] Details = new string[] {
                        $"Reason: {reason}",
                        $"Please try again later"
                    };

                    foreach (var player in Players)
                    {
                        InfoProviderComponent.ProvideSectorInfo(player, Title, Details);
                    }

                    Log.Info($"Gate transfer failed for {Players.Count} players due to {reason}");
                    return false;
                }
            }

           
            TransportSync.RequestGateTransfer(AllGrids, BiggestGrid, destination, spawnPos, targetGate, false);
            return true;
        }
    }
}
