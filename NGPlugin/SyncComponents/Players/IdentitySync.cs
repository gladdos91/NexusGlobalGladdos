using HarmonyLib;
using NexusAPI.Attributes;
using NexusAPI.Networking;
using NGPlugin.Utilities;
using NLog;
using ProtoBuf;
using Sandbox.Definitions;
using Sandbox.Game.GameSystems.BankingAndCurrency;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using SpaceEngineers.Game.World;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using Torch.Managers.PatchManager;
using VRage;
using VRage.Game;
using VRageMath;
using static VRage.MyEntityIdentifier;
using System.ComponentModel;
using System.Windows.Media;
using NGPlugin.BoundarySystem;

namespace NGPlugin.SyncComponents.Players
{
    public class IdentitySync : SyncBase
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();


        private static FieldInfo playerDictionary;
        private static FieldInfo identityDictionary;
        private static ConstructorInfo identityConstructor;
        private static MethodInfo AfterCreateIdentity;
        private static MethodInfo AfterFactionCreated;
        private static MethodInfo AddFaction;

        private static bool serverStarted = false;
        private static bool AllowRequest = true;

        public IdentitySync() { }

        public override void Started()
        {
            serverStarted = true;
            NetSubscriber.TrySubscribe(NexusAPI.Structures.MessageType.IdentitySync, ReceivedMessage);
        }

        public override bool ShouldRun()
        {
            return RegionHandler.isSynced;
        }

        private async void ReceivedMessage(Msg Received)
        {
            

            if (!Received.GetMessage<NewPlayerSyncMessage>(out NewPlayerSyncMessage msg))
                return;



            await AsyncInvoke.InvokeAsync(() =>
            {
                AllowRequest = false;

                try
                {

                    switch (msg.SyncType)
                    {
                        case NewPlayerSyncMessage.PlayerSyncType.Player:
                            log.Warn("Adding player to identity dictionary!");
                            Dictionary<long, MyPlayer.PlayerId> identityDict = (Dictionary<long, MyPlayer.PlayerId>)identityDictionary.GetValue(MySession.Static.Players);
                            ConcurrentDictionary<MyPlayer.PlayerId, long> dict = (ConcurrentDictionary<MyPlayer.PlayerId, long>)playerDictionary.GetValue(MySession.Static.Players);

                            MyPlayer.PlayerId playerId = new MyPlayer.PlayerId(msg.steamID, msg.serialID);

                            if (!dict.ContainsKey(playerId))
                            {
                                dict.TryAdd(playerId, msg.identityID);
                                if (!identityDict.ContainsKey(msg.identityID))
                                {
                                    identityDict.Add(msg.identityID, playerId);
                                }
                            }


                            break;


                        case NewPlayerSyncMessage.PlayerSyncType.Identity:

       

                            MyIdentity ID = MySession.Static.Players.TryGetIdentity(msg.identityObject.IdentityId);

                            //TODO: update the existing identity instead of re-creating. This is fine for now.
                            if (ID != null)
                            {
                                if(ID.DisplayName == msg.identityObject.DisplayName)
                                {
                                    Log.Info($"Verified Identity [Received {msg.identityObject.DisplayName}:{msg.identityObject.IdentityId}] [Local: {ID.DisplayName}:{ID.IdentityId}]", Brushes.SpringGreen);
                                }
                                else
                                {
                                    Log.Fatal($"New Identity already exists! [Received {msg.identityObject.DisplayName}:{msg.identityObject.IdentityId}] [Local: {ID.DisplayName}:{ID.IdentityId}]");
                                }

                                break;
                            }

                            ID = MySession.Static.Players.CreateNewIdentity(msg.identityObject);
                            Log.Info($"Successfully created {ID.DisplayName} : {ID.IdentityId} Identity! IsNPC: {msg.addToNpcs}", Brushes.Coral);

                            if (msg.addToNpcs && !MySession.Static.Players.IdentityIsNpc(ID.IdentityId))
                            {
                                Log.Info($"Marking {ID.DisplayName} : {ID.IdentityId} as NPC!", Brushes.Coral);
                                MySession.Static.Players.MarkIdentityAsNPC(ID.IdentityId);
                            }

                            break;


                        default:

                            break;
                    }

                    AllowRequest = true;
                }
                catch (Exception ex)
                {
                    log.Fatal(ex.ToString());
                }
            });

           
        }


        public override void Patch(PatchManager patcher)
        {
            identityConstructor = AccessTools.Constructor(typeof(MyIdentity), new Type[] { typeof(string), typeof(long), typeof(string), typeof(Vector3) });
            AfterCreateIdentity = AccessTools.Method(typeof(MyPlayerCollection), "AfterCreateIdentity");
            AfterFactionCreated = AccessTools.Method(typeof(MyFactionCollection), "AfterFactionCreated");
            AddFaction = AccessTools.Method(typeof(MyFactionCollection), "Add", new Type[] { typeof(MyFaction) });
            playerDictionary = AccessTools.Field(typeof(MyPlayerCollection), "m_playerIdentityIds");
            identityDictionary = AccessTools.Field(typeof(MyPlayerCollection), "m_identityPlayerIds");

            

            if (playerDictionary == null)
            {
                log.Fatal("Failed to get player identities!");
            }



            base.Patch(patcher);
        }

        



        [PatchPrefix]
        [PatchAttribute(typeof(MyEntityIdentifier), "AllocateId")]
        private static void BeforeAllocateID(ref ID_OBJECT_TYPE objectType, ref ID_ALLOCATION_METHOD generationMethod)
        {
            //All new identities are being passed here
            if (objectType == ID_OBJECT_TYPE.IDENTITY || objectType == ID_OBJECT_TYPE.FACTION)
            {
                generationMethod = ID_ALLOCATION_METHOD.RANDOM;
            }
        }

        [PatchPostfix]
        [PatchAttribute(typeof(MyEntityIdentifier), "AllocateId")]
        private static void AfterAllocateID(long __result, ID_OBJECT_TYPE objectType = ID_OBJECT_TYPE.ENTITY, ID_ALLOCATION_METHOD generationMethod = ID_ALLOCATION_METHOD.RANDOM)
        {
            //Can add a check here to see if the generated identityID already exists... but more than likely it prob doesnt

            //All new identities are being passed here
            if (objectType == ID_OBJECT_TYPE.IDENTITY)
            {
            }
        }




        [PatchPrefix]
        [PatchAttribute(typeof(MySpaceRespawnComponent), "CreateNewIdentity")]
        private static bool CreateNewIdentity(ref MyIdentity __result, string identityName, MyPlayer.PlayerId playerId, string modelName, bool initialPlayer = false)
        {
            //Players should be here. However bots will return steamID as Sync.MyID
            if (playerId.SteamId == Sync.MyId)
                return true;

            bool flag = false;
            //Everything else following this will need to be synced
            //Need to send identity creation message

            long identity = Convert.ToInt64(playerId.SteamId + 100000000000000000);
            Log.Error($"newSteamID: {playerId.SteamId}, unchecked long: {identity}");

            //144115188075855895 - Regular identityID
            //76561198045096439 - Regular steamid
            //100000000000000000
            //9223372036854775807
            //1400000000000000000
            ID_OBJECT_TYPE type;

            //10704571245575246 - Normal entity
            //72057594037927936


            //The identity can already be here without being linked to the player. Link that one instead of making a copy
            __result = MySession.Static.Players.TryGetIdentity(identity);
            if (__result != null)
                return false;

            __result = (MyIdentity)identityConstructor.Invoke(new object[] { identityName, identity, modelName, null });
            AfterCreateIdentity.Invoke(MySession.Static.Players, new object[] { __result, flag, true });

            return false;
        }

        [PatchPostfix]
        [PatchAttribute(typeof(MySpaceRespawnComponent), "CreateNewIdentity")]
        private static void PostCreateNewIdentity(ref MyIdentity __result, string identityName, MyPlayer.PlayerId playerId, string modelName, bool initialPlayer = false)
        {
            if (playerId.SteamId == Sync.MyId || !AllowRequest)
                return;

            if(Main.Config.debugMode)
                Log.Info($"Broadcasting newSteamID: {playerId.SteamId} -> ServerID: {Sync.MyId}", Brushes.Coral);

            /* New PlayerID tied to IdentityID */
            NewPlayerSyncMessage.SendNewPlayer(playerId, __result.IdentityId);
        }

        [PatchPrefix]
        [PatchAttribute(typeof(MyPlayerCollection), "CreateNewPlayerInternal")]
        private static void AfterCreateNewPlayerInternal(MyPlayerCollection __instance, MyNetworkClient steamClient, MyPlayer.PlayerId playerId, MyObjectBuilder_Player playerBuilder)
        {
            return;

            Log.Error($"NewPlayerInternal {playerId.SteamId}-{playerId.SerialId}");

            ConcurrentDictionary<MyPlayer.PlayerId, long> dict = (ConcurrentDictionary<MyPlayer.PlayerId, long>)playerDictionary.GetValue(__instance);
            foreach(var kvp in dict)
            {
                Log.Fatal($"{kvp.Key.SteamId} - {kvp.Key.SerialId} -> {kvp.Value}");
            }

            //MySession.Static.Players.GetOnlinePlayers() doesnt work

            long identityID = __instance.TryGetIdentityId(playerId.SteamId, playerId.SerialId);
            if(identityID == 0)
            {
                Log.Fatal($"Failed to find identityID for {playerId.SteamId}-{playerId.SerialId}");
            }
            else
            {
                Log.Fatal($"Found identityID {identityID} for {playerId.SteamId}-{playerId.SerialId}");
                Log.Error($"After create new player internal {playerId.SteamId} -> {playerBuilder.IdentityId}");
                Log.Error(Environment.StackTrace);
            }
        }
            
        [PatchPostfix]
        [PatchAttribute(typeof(MyPlayerCollection), "AfterCreateIdentity")]
        private static void AfterIdentityCreation(MyIdentity identity, bool addToNpcs = false, bool sendToClients = true)
        {
            //NPCs will be called here

            if (string.IsNullOrEmpty(identity.DisplayName) || !serverStarted || !AllowRequest)
                return;

            

            if(MySession.Static.Players.TryGetPlayerId(identity.IdentityId, out MyPlayer.PlayerId result))
            {
                Log.Error("No such playerid");
            }

            //send identity message
            Log.Info($"{identity.DisplayName} : {identity.IdentityId} created. AddToNPCs: {addToNpcs} SendToClients: {sendToClients}", Brushes.Coral);
            


            NewPlayerSyncMessage.SendNewIdentity(identity, addToNpcs, sendToClients);
        }

        [PatchPrefix]
        [PatchAttribute(typeof(MyFactionCollection), "CreateDefaultFactions")]
        private static bool CreateDefaultFactions(MyFactionCollection __instance)
        {
            SyncBase.StartAll();


            /* This handles all NPC factions */
            foreach (MyFactionDefinition defaultFaction in MyDefinitionManager.Static.GetDefaultFactions())
            {
                if (__instance.TryGetFactionByTag(defaultFaction.Tag) != null)
                {
                    continue;
                }


                // Check if a founder identity already exists with this name to prevent duplication
                MyIdentity existingFounder = null;
                foreach (var identity in MySession.Static.Players.GetAllIdentities())
                {
                    if (identity.DisplayName == defaultFaction.Founder)
                    {
                        existingFounder = identity;
                        break;
                    }
                }

                MyIdentity myIdentity;

                if (existingFounder != null)
                {
                    Log.Info($"Found existing faction founder identity: {existingFounder.DisplayName} (ID: {existingFounder.IdentityId})", Brushes.Yellow);
                    myIdentity = existingFounder;
                }
                else
                {
                    myIdentity = Sync.Players.CreateNewIdentity(defaultFaction.Founder, null, null, false, true);
                    Log.Info($"Created new faction identity: {myIdentity.DisplayName} (ID: {myIdentity.IdentityId})", Brushes.SeaGreen);
                }



                if (myIdentity != null)
                {
                    long num = MyEntityIdentifier.AllocateId(MyEntityIdentifier.ID_OBJECT_TYPE.FACTION);
                    if (!CreateFaction(myIdentity.IdentityId, num, defaultFaction))
                    {
                        // Only remove the identity if we just created it (not if it was pre-existing)
                        if (existingFounder == null)
                        {
                            Sync.Players.RemoveIdentity(myIdentity.IdentityId);
                        }
                    }
                    else
                    {
                        MyBankingSystem.Static.CreateAccount(num, defaultFaction.StartingBalance);
                    }
                }
            }

            return false;
        }

        private static bool CreateFaction(long founderId, long factionId, MyFactionDefinition factionDef, Vector3? customColor = null, Vector3? iconColor = null)
        {
            if (MySession.Static.Factions.Contains(factionId))
            {
                return false;
            }
            if (MySession.Static.MaxFactionsCount > 0 && MySession.Static.Factions.HumansCount() >= MySession.Static.MaxFactionsCount)
            {
                return false;
            }

            MyFaction faction = new MyFaction(factionId, founderId, "", factionDef, customColor, iconColor);
            AddFaction.Invoke(MySession.Static.Factions, new object[] { faction });
            MySession.Static.Factions.AddPlayerToFaction(founderId, factionId);
            AfterFactionCreated.Invoke(null, new object[] { founderId, factionId });
            return true;
        }
    }

    [ProtoContract]
    public class NewPlayerSyncMessage : MessageBase
    {
        public NewPlayerSyncMessage() { }

        public enum PlayerSyncType
        {
            Identity,
            Player
        }

        [ProtoMember(1), DefaultValue(PlayerSyncType.Identity)]
        public PlayerSyncType SyncType = PlayerSyncType.Identity;


        [ProtoMember(5)]
        public MyObjectBuilder_Identity identityObject;

        [ProtoMember(10)]
        public bool addToNpcs;

        [ProtoMember(15), DefaultValue(true)]
        public bool sendToClients = true;




        [ProtoMember(30)]
        public ulong steamID;

        [ProtoMember(35)]
        public int serialID;

        [ProtoMember(40)]
        public long identityID;



        public static void SendNewIdentity(MyIdentity newIdentity, bool addToNpcs = false, bool sendToClients = true)
        {
            NewPlayerSyncMessage identity = new NewPlayerSyncMessage();
            identity.SyncType = PlayerSyncType.Identity;
            identity.identityObject = newIdentity.GetObjectBuilder();
            
            identity.identityID = identity.identityObject.IdentityId;
            identity.addToNpcs = addToNpcs;
            identity.sendToClients = sendToClients;
            identity.Publish(NexusAPI.Structures.MessageType.IdentitySync);
        }

        public static void SendNewPlayer(MyPlayer.PlayerId playerId, long identityID)
        {
            NewPlayerSyncMessage identity = new NewPlayerSyncMessage();
            identity.SyncType = PlayerSyncType.Player;
            identity.steamID = playerId.SteamId;
            identity.serialID = playerId.SerialId;
            identity.identityID = identityID;
            identity.Publish(NexusAPI.Structures.MessageType.IdentitySync);
        }
    }
}
