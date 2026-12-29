using HarmonyLib;
using NexusAPI.Attributes;
using NexusAPI.Messages;
using NexusAPI.Networking;
using NexusAPI.Structures;
using NexusAPI.Utilities;
using NGPlugin.BoundarySystem;
using NLog;
using Sandbox.Engine.Networking;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using VRage.Game;
using VRage.Game.ObjectBuilders.Components.BankingAndCurrency;
using VRage.GameServices;
using VRage.ObjectBuilders;
using VRage.ObjectBuilders.Private;
using NGPlugin.SyncComponents.Chat;

namespace NGPlugin.SyncComponents.Servers
{
    public class SaveSync : SyncBase
    {
        private static Logger Log = LogManager.GetCurrentClassLogger();
        private static byte[] data = null;
        private static bool newSave = false;

        public static event EventHandler ServerSaved;

        public override bool ShouldRun()
        {
            return RegionHandler.isSynced;
        }

        public override void Started()
        {
            //If this is a new save, we need to immediately save it to controller
            if(newSave)
            {
                MySession.Static.Save();
            }
        }


        [PatchPostfix]
        [PatchAttribute(typeof(MyLocalCache), "LoadCheckpoint")]
        private static void GetServerCheckpointAsync(ref MyObjectBuilder_Checkpoint __result, string sessionDirectory, ulong sizeInBytes, VRage.Library.Utils.MyGameModeEnum? forceGameMode = null, MyOnlineModeEnum? forceOnlineMode = null)
        {
            Log.Info("ServerLoading started on ID: " + ServerID + "! Requesting save from controller!", Brushes.Coral);
            CommandSync.SetLoadingTime();
            //Create new structure request
            ServerSaveStructure structure = new ServerSaveStructure();
            structure.RequestingSave = true;


            bool success = false;
            while (!success)
            {
                success = structure.DirectSendToController(DirectMsgType.SaveRequest, GetSave).Result;

                if (!success)
                {
                    Log.Fatal("FAILED TO GET REPLY FROM CONTROLLER!");
                    Thread.Sleep(2500);
                }
            }

            //Check to confirm data is there before trying to decompress and merge
            if (data == null)
            {
                Log.Info("Received Empty Save! Setting up a New World!", Brushes.Coral);
                return;
            }

            float size = data.Length / 100000f;

            Log.Info($"Received Save from Controller [Compressed Size {size.ToString("0.00")} mb]", Brushes.Coral);


            if (!MyObjectBuilderSerializer.DeserializeXML(data.Decompress(), out MyObjectBuilder_Checkpoint objectBuilder, out sizeInBytes) || objectBuilder == null || objectBuilder.CurrentSector == null)
            {
                __result = null;
                Log.Fatal("Failed to deserialize sandbox from controller! Is this a valid file??");
            }

            __result = MergeSandboxes(objectBuilder, __result);

            if (Main.Config.debugMode)
                Log.Info("Sandbox merging completed!");
        }


        private static MyObjectBuilder_Checkpoint MergeSandboxes(MyObjectBuilder_Checkpoint Master, MyObjectBuilder_Checkpoint Local)
        {
            Master.CurrentSector = Local.CurrentSector;
            Master.ElapsedGameTime = Local.ElapsedGameTime;
            Master.SessionName = Local.SessionName;
            Master.SpectatorPosition = Local.SpectatorPosition;
            Master.SpectatorSpeed = Local.SpectatorSpeed;
            Master.SpectatorIsLightOn = Local.SpectatorIsLightOn;
            Master.CameraEntity = Local.CameraEntity;
            Master.Password = Local.Password;
            Master.Description = Local.Description;
            Master.LastSaveTime = Local.LastSaveTime;
            Master.SpectatorDistance = Local.SpectatorDistance;
            Master.WorkshopId = Local.WorkshopId;
            Master.WorkshopId1 = Local.WorkshopId1;



            Master.Settings = Local.Settings;
            Master.AppVersion = 1201014; //Setting to max because torch
            Master.Scenario = Local.Scenario;
            Master.RespawnCooldowns = Local.RespawnCooldowns;
            Master.PreviousEnvironmentHostility = Local.PreviousEnvironmentHostility;

            Master.GameDefinition = Local.GameDefinition;
            Master.InGameTime = Local.InGameTime;
            Master.CustomSkybox = Local.CustomSkybox;




            Master.Mods = Local.Mods;
            Master.ChatHistory = Local.ChatHistory;


            Master.ConnectedPlayers = Local.ConnectedPlayers;
            Master.DisconnectedPlayers = Local.DisconnectedPlayers;



            Master.ControlledEntities = Local.ControlledEntities;


            Master.Clients = Local.Clients;
            Master.ScriptManagerData = Local.ScriptManagerData;


            //Fix GPS Stuff (This shouldnt matter even if its sectored or not)
            Master.Gps = Local.Gps;


            MyObjectBuilder_SessionComponent masterBank;
            Master.SessionComponents.TryFind(x => x is MyObjectBuilder_BankingSystem, out masterBank);
                

            //Remove any local banking crap
            Local.SessionComponents.RemoveAll(x => x is MyObjectBuilder_BankingSystem);

            //Load only local session components
            Master.SessionComponents.Clear();
            Master.SessionComponents.AddRange(Local.SessionComponents);

            if(masterBank != null)
                Master.SessionComponents.Add(masterBank);



            //Player Identities & Characters
            for (int i = 0; i < Master.Identities.Count; i++)
            {
                long IdentityID = Master.Identities[i].IdentityId;

                //need to work on this
                try
                {
                    if (!Local.Identities.TryFind(x => x.IdentityId == IdentityID, out MyObjectBuilder_Identity Identity))
                        continue;

                    Master.Identities[i].SavedCharacters = Identity.SavedCharacters;
                    Master.Identities[i].TransferedPCUDelta = Identity.TransferedPCUDelta;
                    Master.Identities[i].BlockLimitModifier = Identity.BlockLimitModifier;
                    Master.Identities[i].RespawnShips = Identity.RespawnShips;
                    Master.Identities[i].LastDeathPosition = Identity.LastDeathPosition;
                    Master.Identities[i].ActiveContracts = Identity.ActiveContracts;

                }
                catch
                {
                    continue;
                }
            }


            KeepLocalPlayerIdentities(Master, Local);


            //Faction mapping
            ParallelTasks.Parallel.For(0, Master.Factions.Factions.Count, i =>
            {
                var LocalFaction = Local.Factions.Factions.FirstOrDefault(x => x.FactionId == Master.Factions.Factions[i].FactionId);

                if (LocalFaction == null)
                    return;


                Master.Factions.Factions[i].TransferedPCUDelta = LocalFaction.TransferedPCUDelta;
                Master.Factions.Factions[i].Score = LocalFaction.Score;


                if (Master.Factions.Factions[i].FactionType != MyFactionTypes.PlayerMade)
                {
                    Master.Factions.Factions[i].Stations = LocalFaction.Stations;
                }

            });

            cleanupSave(Master);
            return Master;
        }

        /// <summary>
        /// The controller keeps the save of whichever server saved last. That server may not know which identity a player
        /// has on this server, and the player would then get a new identity here and lose their faction and grids.
        /// </summary>
        private static void KeepLocalPlayerIdentities(MyObjectBuilder_Checkpoint Master, MyObjectBuilder_Checkpoint Local)
        {
            if (Master.AllPlayersData == null || Local.AllPlayersData == null)
                return;

            HashSet<long> knownIdentities = new HashSet<long>(Master.Identities.Select(x => x.IdentityId));
            HashSet<long> usedIdentities = new HashSet<long>(Master.AllPlayersData.Dictionary.Values.Select(x => x.IdentityId));

            foreach (var player in Local.AllPlayersData.Dictionary)
            {
                //NPCs are cleaned up later
                if (player.Key.SerialId != 0 || Master.AllPlayersData.Dictionary.ContainsKey(player.Key))
                    continue;

                //An identity can only belong to one player
                if (!knownIdentities.Contains(player.Value.IdentityId) || !usedIdentities.Add(player.Value.IdentityId))
                    continue;

                Master.AllPlayersData.Dictionary.Add(player.Key, player.Value);
                Log.Info($"Kept identity {player.Value.IdentityId} for {player.Value.DisplayName}. It was missing in the save from the controller", Brushes.Coral);
            }
        }

        private static bool GetSave(Msg message, bool success)
        {
            if(!success)
                return false;

            if(!message.GetMessage(out ServerSaveStructure msg))
                return false;


            data = msg.SaveData;
            newSave = msg.EmptySave;


            if (msg.EmptySave)
                return true;

            return data != null;
        }


        [PatchPrefix]
        [PatchAttribute(typeof(MyLocalCache), "SaveCheckpoint", new Type[] { typeof(MyObjectBuilder_Checkpoint), typeof(string), typeof(ulong), typeof(List<MyCloudFile>) }, new ArgumentType[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Ref, ArgumentType.Normal })]
        private static void BeforeSave(ref MyObjectBuilder_Checkpoint checkpoint, string sessionPath, ulong sizeInBytes, List<MyCloudFile> fileList)
        {
            cleanupSave(checkpoint);
        }



        [PatchPostfix]
        [PatchAttribute(typeof(MyLocalCache), "SaveCheckpoint", new Type[] { typeof(MyObjectBuilder_Checkpoint), typeof(string), typeof(ulong), typeof(List<MyCloudFile>) }, new ArgumentType[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Ref, ArgumentType.Normal })]
        private static void AfterSave(bool __result, MyObjectBuilder_Checkpoint checkpoint, string sessionPath, ulong sizeInBytes, List<MyCloudFile> fileList)
        {
            if (!__result)
                return;


            //Invoke the local server saved event. This was null in some areas
            ServerSaved?.Invoke(null, EventArgs.Empty);

           

            try 
            {
                ServerSaveStructure structure = new ServerSaveStructure();
                using (var memoryStream = new MemoryStream())
                {

                    //Cleans up useless data being sent to controller
                    cleanupControllerSave(checkpoint);
                    MyObjectBuilderSerializerKeen.SerializeXML(memoryStream, checkpoint, MyObjectBuilderSerializerKeen.XmlCompression.Uncompressed);
                    structure.SaveData = memoryStream.ToArray().Compress();
                }

                structure.Publish(MessageType.SavePublished, 1);
                Log.Info("Sent Latest Save to Controller", Brushes.SpringGreen);
            }
            catch (Exception ex)
            {
                Log.Fatal(ex);

            }



        }



        static Stopwatch cleanupWatch = new Stopwatch();
        private static void cleanupSave(MyObjectBuilder_Checkpoint checkpoint)
        {
            Log.Info("Starting Nexus Sandbox Cleanup!");
            cleanupWatch.Restart();

            // Step 0: Deduplicate default NPC faction founder identities (fix for accumulated duplicates)
            int removedDuplicateIdentities = 0;

            // Get list of NPC faction founder names from the checkpoint itself
            HashSet<string> npcFactionFounderNames = new HashSet<string>();
            foreach (var faction in checkpoint.Factions.Factions)
            {
                // Only consider non-player-made (default/NPC) factions
                if (faction.FactionType != MyFactionTypes.PlayerMade)
                {
                    // Get the founder's name from members
                    foreach (var member in faction.Members)
                    {
                        if (member.IsFounder)
                        {
                            var founderIdentity = checkpoint.Identities.FirstOrDefault(id => id.IdentityId == member.PlayerId);
                            if (founderIdentity != null)
                            {
                                npcFactionFounderNames.Add(founderIdentity.DisplayName);
                            }
                            break; // Only one founder per faction
                        }
                    }
                }
            }

            // Only deduplicate identities that match NPC faction founder names
            Dictionary<string, List<MyObjectBuilder_Identity>> npcFoundersByName = new Dictionary<string, List<MyObjectBuilder_Identity>>();

            // Group identities by DisplayName, but ONLY for known NPC faction founders
            foreach (var identity in checkpoint.Identities)
            {
                // Only process if:
                // 1. This is a known NPC faction founder name
                // 2. It's in NonPlayerIdentities list (confirms it's an NPC, not a player)
                if (npcFactionFounderNames.Contains(identity.DisplayName) && 
                    checkpoint.NonPlayerIdentities.Contains(identity.IdentityId))
                {
                    if (!npcFoundersByName.ContainsKey(identity.DisplayName))
                    {
                        npcFoundersByName[identity.DisplayName] = new List<MyObjectBuilder_Identity>();
                    }
                    npcFoundersByName[identity.DisplayName].Add(identity);
                }
            }

            // Find and remove duplicates, keeping the one that's actually used as a faction founder
            foreach (var kvp in npcFoundersByName)
            {
                if (kvp.Value.Count > 1)
                {
                    Log.Info($"Found {kvp.Value.Count} duplicate NPC faction founder identities for '{kvp.Key}'", Brushes.Yellow);

                    // Find which identity is actually used as a faction founder/leader
                    MyObjectBuilder_Identity keepIdentity = null;
                    foreach (var faction in checkpoint.Factions.Factions)
                    {
                        // Only check non-player-made factions (default/NPC factions)
                        if (faction.FactionType != MyFactionTypes.PlayerMade)
                        {
                            foreach (var member in faction.Members)
                            {
                                var matchingIdentity = kvp.Value.FirstOrDefault(id => id.IdentityId == member.PlayerId && (member.IsFounder || member.IsLeader));
                                if (matchingIdentity != null)
                                {
                                    keepIdentity = matchingIdentity;
                                    break;
                                }
                            }
                        }
                        if (keepIdentity != null) break;
                    }

                    // If no active founder found, keep the most recent one (highest ID, likely the latest)
                    if (keepIdentity == null)
                    {
                        keepIdentity = kvp.Value.OrderByDescending(id => id.IdentityId).First();
                        Log.Warn($"No active founder found for '{kvp.Key}', keeping most recent ID: {keepIdentity.IdentityId}");
                    }

                    // Remove all others
                    foreach (var identity in kvp.Value)
                    {
                        if (identity.IdentityId != keepIdentity.IdentityId)
                        {
                            checkpoint.Identities.Remove(identity);
                            checkpoint.NonPlayerIdentities.Remove(identity.IdentityId);
                            removedDuplicateIdentities++;
                            Log.Info($"Removed duplicate NPC founder identity: {identity.DisplayName} (ID: {identity.IdentityId})");
                        }
                    }
                }
            }

            if (removedDuplicateIdentities > 0)
            {
                Log.Info($"Removed {removedDuplicateIdentities} duplicate NPC faction founder identities", Brushes.SpringGreen);
            }

            // Track NPCs to remove
            List<KeyValuePair<MyObjectBuilder_Checkpoint.PlayerId, MyObjectBuilder_Player>> removedPlayers = 
                new List<KeyValuePair<MyObjectBuilder_Checkpoint.PlayerId, MyObjectBuilder_Player>>();
            List<long> npcIdentityIds = new List<long>();
            List<long> deadNPCIdentities = new List<long>();

            // Step 1: Identify all NPC players (SerialId != 0 indicates NPC)
            foreach (var kvp in checkpoint.AllPlayersData.Dictionary)
            {
                if (kvp.Key.SerialId != 0)
                {
                    removedPlayers.Add(kvp);
                    npcIdentityIds.Add(kvp.Value.IdentityId);
                    Log.Info($"NPC Found: {kvp.Key.ClientId} {kvp.Key.SerialId} - {kvp.Value.DisplayName}");
                }
            }

            // Step 1b: Identify "dead" NPCs (NPCs with no meaningful data that should be culled)
            // These are NPCs that spawned, died, and left no active traces except in faction/damage records

            // First, collect all faction leader/founder IDs to protect them
            HashSet<long> factionLeaderIds = new HashSet<long>();
            foreach (var faction in checkpoint.Factions.Factions)
            {
                foreach (var member in faction.Members)
                {
                    if (member.IsLeader || member.IsFounder)
                    {
                        factionLeaderIds.Add(member.PlayerId);
                    }
                }
            }

            foreach (var identity in checkpoint.Identities)
            {
                // Skip real player identities
                if (checkpoint.AllPlayersData.Dictionary.Values.Any(p => p.IdentityId == identity.IdentityId))
                    continue;

                // ⭐ CRITICAL: Skip faction leaders/founders - they must be preserved
                if (factionLeaderIds.Contains(identity.IdentityId))
                {
                    Log.Debug($"Protecting faction leader/founder: {identity.IdentityId} - {identity.DisplayName}");
                    continue;
                }

                // Identify dead/orphaned NPCs: No character entity, empty saved data, no active presence
                bool isDeadNPC = identity.CharacterEntityId == 0 && 
                                 (identity.SavedCharacters == null || identity.SavedCharacters.Count == 0) &&
                                 (identity.RespawnShips == null || identity.RespawnShips.Count == 0) &&
                                 identity.LastLogoutTime < DateTime.Now.AddDays(-1); // Last activity > 1 day ago

                if (isDeadNPC && checkpoint.NonPlayerIdentities.Contains(identity.IdentityId))
                {
                    deadNPCIdentities.Add(identity.IdentityId);
                    Log.Info($"Dead NPC Found: {identity.IdentityId} - {identity.DisplayName} (IsGlobalEncounterSpawner={identity.IsGlobalEncounterSpawner})");
                }
                // Note: Even if IsGlobalEncounterSpawner is true, if it's dead/orphaned, it still gets cleaned up
                // The IsGlobalEncounterSpawner flag alone is not sufficient to protect an identity
            }

            // Step 2: Remove active NPCs from AllPlayersData and clear their identity data
            int cleanedIdentities = 0;
            foreach (var key in removedPlayers)
            {
                checkpoint.AllPlayersData.Dictionary.Remove(key.Key);

                if (checkpoint.Identities.TryFind(x => x.IdentityId == key.Value.IdentityId, out var npcIdentity))
                {
                    // ⭐ CRITICAL: Clear all character and ship data
                    if (npcIdentity.SavedCharacters != null)
                    {
                        npcIdentity.SavedCharacters.Clear();
                        Log.Debug($"Cleared saved characters for NPC {npcIdentity.DisplayName}");
                    }

                    if (npcIdentity.RespawnShips != null)
                    {
                        npcIdentity.RespawnShips.Clear();
                        Log.Debug($"Cleared respawn ships for NPC {npcIdentity.DisplayName}");
                    }

                    cleanedIdentities++;
                    checkpoint.Identities.Remove(npcIdentity);
                    Log.Info($"Removed NPC identity {npcIdentity.IdentityId} - {npcIdentity.DisplayName}");
                }
            }

            // Step 2b: Remove dead NPC identities completely
            int removedDeadNPCs = 0;
            foreach (var deadId in deadNPCIdentities)
            {
                if (checkpoint.Identities.TryFind(x => x.IdentityId == deadId, out var deadIdentity))
                {
                    checkpoint.Identities.Remove(deadIdentity);
                    checkpoint.NonPlayerIdentities.Remove(deadId);
                    removedDeadNPCs++;
                    Log.Info($"Removed dead NPC {deadId} - {deadIdentity.DisplayName}");
                }
            }

           

            // Combine all NPC IDs for reference cleanup
            var allNPCIds = new List<long>(npcIdentityIds);
            allNPCIds.AddRange(deadNPCIdentities);

            // Step 3: Remove NPCs from faction players dictionary
            int npcFactionPlayers = 0;
            foreach (var kvp in checkpoint.Factions.Players.Dictionary.ToList())
            {
                if (!checkpoint.Identities.TryFind(x => x.IdentityId == kvp.Key, out _))
                {
                    npcFactionPlayers++;
                    checkpoint.Factions.Players.Dictionary.Remove(kvp.Key);
                    Log.Debug($"Removing NPC {kvp.Key} from faction players dictionary");
                }
            }

            // Step 4: Clean faction members and remove empty factions
            List<string> registeredTags = new List<string>();
            int removedFactionMembers = 0;

            for (int i = checkpoint.Factions.Factions.Count - 1; i >= 0; i--)
            {
                // Remove NPC members from this faction
                for (int j = checkpoint.Factions.Factions[i].Members.Count() - 1; j >= 0; j--)
                {
                    long memberId = checkpoint.Factions.Factions[i].Members[j].PlayerId;
                    if (allNPCIds.Contains(memberId) || 
                        !checkpoint.Identities.TryFind(x => x.IdentityId == memberId, out _))
                    {
                        removedFactionMembers++;
                        checkpoint.Factions.Factions[i].Members.RemoveAt(j);
                        Log.Debug($"Removed member {memberId} from faction {checkpoint.Factions.Factions[i].Tag}");
                    }
                }

                // Check for duplicate faction tags
                if (registeredTags.Contains(checkpoint.Factions.Factions[i].Tag))
                {
                    Log.Info($"Removing duplicate faction tag: {checkpoint.Factions.Factions[i].Tag}");
                    checkpoint.Factions.Factions.RemoveAt(i);
                }
                else
                {
                    registeredTags.Add(checkpoint.Factions.Factions[i].Tag);
                }
            }

            // Step 5: Clean faction relations involving NPCs
            int removedFactionRelations = 0;
            for (int i = checkpoint.Factions.RelationsWithPlayers.Count - 1; i >= 0; i--)
            {
                if (allNPCIds.Contains(checkpoint.Factions.RelationsWithPlayers[i].PlayerId) ||
                    !checkpoint.Identities.TryFind(x => x.IdentityId == checkpoint.Factions.RelationsWithPlayers[i].PlayerId, out _))
                {
                    removedFactionRelations++;
                    checkpoint.Factions.RelationsWithPlayers.RemoveAt(i);
                }
            }

            // Step 6: Clean NonPlayerIdentities references that point to removed NPCs
            int removedNPIdentityRefs = 0;
            for (int i = checkpoint.NonPlayerIdentities.Count - 1; i >= 0; i--)
            {
                if (!checkpoint.Identities.TryFind(x => x.IdentityId == checkpoint.NonPlayerIdentities[i], out _))
                {
                    removedNPIdentityRefs++;
                    checkpoint.NonPlayerIdentities.RemoveAt(i);
                }
            }

            // Step 7: Clean banking system accounts for removed owners
            int removedBankAccounts = 0;
            MyObjectBuilder_SessionComponent bankingComponent;
            if (checkpoint.SessionComponents.TryFind(x => x is MyObjectBuilder_BankingSystem, out bankingComponent))
            {
                var bankSystem = bankingComponent as MyObjectBuilder_BankingSystem;
                if (bankSystem?.Accounts != null)
                {
                    for (int i = bankSystem.Accounts.Count - 1; i >= 0; i--)
                    {
                        long ownerIdentifier = bankSystem.Accounts[i].OwnerIdentifier;
                        long accountOwnerIdentifier = bankSystem.Accounts[i].Account?.OwnerIdentifier ?? 0;

                        // Check if entry owner exists (could be a player identity or faction)
                        bool entryOwnerExists = checkpoint.Identities.TryFind(x => x.IdentityId == ownerIdentifier, out _) ||
                                               checkpoint.Factions.Factions.Any(f => f.FactionId == ownerIdentifier);

                        // Check if account owner exists (could be a player identity or faction)
                        bool accountOwnerExists = accountOwnerIdentifier == 0 || 
                                                 checkpoint.Identities.TryFind(x => x.IdentityId == accountOwnerIdentifier, out _) ||
                                                 checkpoint.Factions.Factions.Any(f => f.FactionId == accountOwnerIdentifier);

                        if (!entryOwnerExists || !accountOwnerExists)
                        {
                            removedBankAccounts++;
                            Log.Debug($"Removing bank account - Entry owner: {ownerIdentifier} (exists: {entryOwnerExists}), Account owner: {accountOwnerIdentifier} (exists: {accountOwnerExists})");
                            bankSystem.Accounts.RemoveAt(i);
                        }
                    }
                }
            }

            Log.Info($"Sandbox cleanup removed: {removedDuplicateIdentities} duplicate identities, {cleanedIdentities} NPC identities, {removedDeadNPCs} dead NPCs, {npcFactionPlayers} faction player refs, " +
                $"{removedFactionMembers} faction members, {removedFactionRelations} faction relations, {removedNPIdentityRefs} NP-identity refs, {removedBankAccounts} invalid bank accounts", 
                Brushes.Coral);
            Log.Info($"Sandbox cleanup took {cleanupWatch.ElapsedMilliseconds}ms", Brushes.SpringGreen);
            cleanupWatch.Stop();



        }

        /// <summary>
        /// This needs to be call before serializing to controller
        /// </summary>
        /// <param name="checkpoint"></param>
        private static void cleanupControllerSave(MyObjectBuilder_Checkpoint checkpoint)
        {
            for (int i = checkpoint.Factions.Factions.Count - 1; i >= 0; i--)
            {
                checkpoint.Factions.Factions[i].Stations.Clear();
            }

            checkpoint.Gps.Dictionary.Clear();
            checkpoint.Settings = null;
            checkpoint.ScriptManagerData = null;
            checkpoint.Mods = null;
            checkpoint.CharacterToolbar = null;
            checkpoint.ChatHistory = null;
            checkpoint.ControlledEntities = null;

            checkpoint.SessionComponents.RemoveAll(x => !(x is MyObjectBuilder_BankingSystem));

        }




    }
}
