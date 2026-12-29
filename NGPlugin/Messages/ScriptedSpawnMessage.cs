using NexusAPI.Networking;
using NexusAPI.Utilities;
using NGPlugin.BoundarySystem;
using NGPlugin.Config;
using NGPlugin.Scripts;
using NGPlugin.Utilities;
using NLog;
using ProtoBuf;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VRage.Game;
using VRage.ObjectBuilders.Private;
using VRageMath;

namespace NGPlugin.Messages
{

    //Hopefully this deserializes properly

    [ProtoContract]
    public class ScriptSpawnMessage : MessageBase
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        public bool ReturnToLastServer;

        [ProtoMember(5)]
        public byte ToServerID { get; set; }

        [ProtoMember(6)]
        public byte FromServerID { get; set; }

        [ProtoMember(15)]
        public string PadCustomData;

        [ProtoMember(16)]
        public string ScriptName;

        [ProtoMember(17)]
        public string PrefabName;

        [ProtoMember(18)]
        public byte[] CompressedPrefabXML { get; set; }


        [ProtoMember(20)]
        public List<ulong> ContainedPlayers;

        [ProtoMember(50)]
        public Vector3D GridSpawnPosition;

        [ProtoMember(55, IsRequired = true)]
        public List<PlayerItem> playerOBData = new List<PlayerItem>();

        [ProtoMember(60)]
        public SpawnPadAPI UsedPad;



        public List<MyObjectBuilder_CubeGrid> SpawningGrids = new List<MyObjectBuilder_CubeGrid>();
        public bool alignToGravity = true;
        public CompiledScriptAPI script = null;



        public async Task<bool> SpawnMessage()
        {
            //Has to happen before the grids get their owner and the pilots are seated. Players from this server already
            //have the right identity, and a local spawn from the mod API blocks the game thread, so don't wait for it.
            if (FromServerID != RegionHandler.ThisServer.ServerID && !await AsyncInvoke.InvokeAsync(AssignIdentities))
                return false;

            if(!TryLoadObjectBuilders())
                return false;



            int TimeMS = 10000;
            var spawnTask = Spawn();

            if (await Task.WhenAny(spawnTask, Task.Delay(TimeMS)) != spawnTask)
            {
                Log.Fatal($"Spawn failed within the allotted time frame of {TimeMS / 1000}s");
                return false;
            }


            return true;
        }

        /// <summary>
        /// A player can have a different identity ID on the lobby than on this server. The characters arrive with the
        /// lobby's ID, and the game can't match a character with an unknown ID to its player. A pilot that is seated
        /// that way has no HUD and shows as disconnected until they leave the seat and rejoin.
        /// Needs to run on the game thread.
        /// </summary>
        private bool AssignIdentities()
        {
            foreach (var player in playerOBData)
            {
                long identityID = player.GetIdentityID();
                if (identityID == 0)
                {
                    Log.Fatal($"Failed to find or create an identity for {player.PlayerName} [{player.SteamID}]. Aborting spawn!");
                    return false;
                }

                if (identityID != player.OldIdentityID)
                    Log.Info($"{player.PlayerName} has identity {player.OldIdentityID} on server {FromServerID} and {identityID} on this server");
            }

            return true;
        }

        private bool TryLoadObjectBuilders()
        {
            try
            {
                //Confirm if we are loading grids
                if (this.CompressedPrefabXML != null && this.CompressedPrefabXML.Length > 0)
                {


                    if (!MyObjectBuilderSerializerKeen.DeserializeXML(this.CompressedPrefabXML.Decompress(), out MyObjectBuilder_Definitions myObjectBuilder_Definitions, out ulong fileSize))
                        return false;
                    
                    
                    //If its a blueprint or a regular ship builder BP
                    if (myObjectBuilder_Definitions.Prefabs != null && myObjectBuilder_Definitions.Prefabs.Count() != 0)
                    {
                        foreach (var prefab in myObjectBuilder_Definitions.Prefabs)
                        {
                            SpawningGrids.AddRange(prefab.CubeGrids.ToList());
                        }
                    }
                    else if (myObjectBuilder_Definitions.ShipBlueprints != null && myObjectBuilder_Definitions.ShipBlueprints.Count() != 0)
                    {
                        foreach (var shipBlueprint in myObjectBuilder_Definitions.ShipBlueprints)
                        {
                            SpawningGrids.AddRange(shipBlueprint.CubeGrids.ToList());
                        }
                    }
                    else
                    {
                        Log.Fatal("Invalid shipbuilder XML format or file is empty!");
                        return false;
                    }
                }

                //Transfer grids to first owner
                GameUtils.TransferAuthorshipAndOwnership(SpawningGrids, ContainedPlayers.First());


                return true;

            }
            catch (Exception ex)
            {

                Log.Fatal(ex);
                return false;
            }




        }




        private async Task<bool> Spawn()
        {
            try
            {
                //Target SpawnPOS
                GridSpawnPosition = Vector3D.Zero;

                //Check script
                if (!string.IsNullOrEmpty(this.ScriptName))
                {

                    if (!ScriptCompiler.TryGetScript(this.ScriptName, out script))
                    {
                        Log.Fatal("Failed to find or compile script");
                        return false;
                    }

                    await script.CompiledObject.InboundSpawnPad_Pre(this);
                }


                /* If we are just spawning characters */
                if(SpawningGrids.Count == 0)
                {
                    SpawnCharactersAtPoint();
                }
                else
                {
                    SpawnCharactersInGrid();
                    MyEntities.RemapObjectBuilderCollection(SpawningGrids);

                    ParallelSpawner Spawner = new ParallelSpawner(SpawningGrids, playerOBData, SpawnAction);
                    return await Spawner.Start(GridSpawnPosition, false);
                }



                return true;
            }
            catch(Exception ex)
            {
                Log.Fatal(ex);
                return false;
            }
        }

        private void SpawnCharactersAtPoint()
        {
            AsyncInvoke.InvokeAsync(() => 
            {
                foreach (var player in this.playerOBData)
                {
                    if (player.CharacterBuilder == null)
                        continue;

                    //If this isnt the target server then we need to spawn and create the character
                    if(FromServerID != RegionHandler.ThisServer.ServerID)
                    {
                        player.TrySpawnCharacter(out _);
                    }
                    else
                    {
                        player.TeleportPlayerToPosition();
                    }

          

                    //Check if any players failed to spawn?
                }
            });
        }

        private void SpawnCharactersInGrid()
        {
            if (playerOBData.Count == 0)
                return;

           

            try
            {
                int counter = 0;

                List<MyObjectBuilder_Cockpit> Seats = new List<MyObjectBuilder_Cockpit>();
                var BiggestGrid = SpawningGrids.MaxBy(x => x.CubeBlocks.Count);

                
                var BiggestGridCockpits = BiggestGrid.CubeBlocks.Where(x => x is MyObjectBuilder_Cockpit cockpit).ToList().ConvertAll(x => (MyObjectBuilder_Cockpit)x);
                var MainCockpit = BiggestGridCockpits.FirstOrDefault(x => x.IsMainCockpit);
                
                if (BiggestGridCockpits.Count == 0 || BiggestGridCockpits.Count < playerOBData.Count)
                {
                    Log.Error("SpawnGrid doesnt have enough cockpits for players!");
                    return;
                }


                //Spawn first player in main cockpit.
                if (MainCockpit != null)
                {
                    MainCockpit.ShareMode = MyOwnershipShareModeEnum.All;
                    MainCockpit.Pilot = playerOBData[0].CharacterBuilder;
                    BiggestGridCockpits.Remove(MainCockpit);
                    counter++;
                }


                //Spawn all characters in
                for (int i = counter; i < playerOBData.Count; i++)
                {
                    if (BiggestGridCockpits[i].Pilot != null)
                        continue;

                    BiggestGridCockpits[i].ShareMode = MyOwnershipShareModeEnum.All;
                    BiggestGridCockpits[i].Pilot = playerOBData[i].CharacterBuilder;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        private void SpawnAction(HashSet<MyCubeGrid> grids)
        {
            GridTransportMessage.SpawnCharactersInGrid(grids, playerOBData);

            if(script != null)
            {
                //Inbound Script SpawnPad_POST
                script.CompiledObject.InboundSpawnPad_Post(grids);
            }
        }

        public void NotifyPlayers(string message, int DisappearTimeMS = 8000 )
        {
            foreach(var player in ContainedPlayers)
            {

                long playerid = MySession.Static.Players.TryGetIdentityId(player);
                if (playerid == 0)
                    continue;

                MyVisualScriptLogicProvider.ShowNotification(message, DisappearTimeMS, "White", playerid);
            }
        }
    }

}
