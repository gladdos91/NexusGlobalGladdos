using NGPlugin.Utilities;
using NLog;
using ProtoBuf;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Screens.Helpers;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace NGPlugin.BoundarySystem
{
    [ProtoContract]
    public class PlayerItem
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        [ProtoMember(1)]
        public string PlayerName { get; private set; }

        [ProtoMember(2)]
        public ulong SteamID { get; private set; }

        [ProtoMember(3)]
        public long IdentityID { get; private set; }

        [ProtoMember(4)]
        public long OldIdentityID { get; private set; }

        [ProtoMember(10)]
        public MyObjectBuilder_Character CharacterBuilder { get; private set; }

        [ProtoMember(12), DefaultValue(true)]
        public bool IsInSeat = true;

        [ProtoMember(13), DefaultValue(false)]
        public bool IsOnLadder = false;

        [ProtoMember(14), DefaultValue(false)]
        public long LadderEntityId = 0;

        [ProtoMember(15)]
        public Vector3D OriginalGridPos { get; private set; }

        [ProtoMember(20)]
        public MyObjectBuilder_Toolbar CharacterToolBar { get; private set; }


        [ProtoMember(30)]
        public Vector3D Position { get; set; }


        public PlayerItem(string Name, ulong PlayerSteamID, long PlayerIdentityID, MyObjectBuilder_Character Character, Vector3D CharacterPos)
        {
            PlayerName = Name;
            SteamID = PlayerSteamID;
            IdentityID = PlayerIdentityID;
            CharacterBuilder = Character;
            Position = CharacterPos;
            OldIdentityID = IdentityID;

            //Clear relative dampening entity
            CharacterBuilder.RelativeDampeningEntity = 0;

            Log.Info($"MovementState: {CharacterBuilder.MovementState}");
            Log.Info($"DampenersEnabled: {CharacterBuilder.DampenersEnabled}");
            Log.Info($"Jetpack Enabled: {CharacterBuilder.JetpackEnabled}");
            foreach (var component in CharacterBuilder.ComponentContainer.Components)
            {
                //Do i need this??
                Log.Info($"Component: {component.TypeId} - {component.Component?.SubtypeName}");
            }

            foreach (var item in CharacterBuilder.EnabledComponents)
            {
                Log.Info($"EnabledComponent: {item}");
            }



            SetCharacterToolBar();
        }

        public PlayerItem(MyCharacter character)
        {
            PlayerName = character.DisplayName;
            SteamID = character.ControlSteamId;
            IdentityID = character.GetPlayerIdentityId();
            Position = character.PositionComp.GetPosition();
            CharacterBuilder = (MyObjectBuilder_Character)character.GetObjectBuilder();


            //Clear relative dampening entity
            CharacterBuilder.RelativeDampeningEntity = 0;

            Log.Info($"MovementState: {CharacterBuilder.MovementState}");
            Log.Info($"DampenersEnabled: {CharacterBuilder.DampenersEnabled}");
            Log.Info($"Jetpack Enabled: {CharacterBuilder.JetpackEnabled}");
            foreach (var component in CharacterBuilder.ComponentContainer.Components)
            {
                //Do i need this??
                Log.Info($"Component: {component.TypeId} - {component.Component?.SubtypeName}");
            }

            foreach(var item in CharacterBuilder.EnabledComponents)
            {
                Log.Info($"EnabledComponent: {item}");
            }

 


            OldIdentityID = IdentityID;
            SetCharacterToolBar();
        }


        public PlayerItem(string Name, ulong PlayerSteamID, MyObjectBuilder_Character Character)
        {
            PlayerName = Name;
            SteamID = PlayerSteamID;
            CharacterBuilder = Character;
            Position = Character.PositionAndOrientation.Value.Position;
            OldIdentityID = Character.OwningPlayerIdentityId ?? 0;
        }

        public void SetInSeat(bool value, Vector3D BiggestGridPos)
        {
            IsInSeat = value;
            OriginalGridPos = BiggestGridPos;
        }

        public void SetLadder(long ladderEntityID)
        {
            this.LadderEntityId = ladderEntityID;
            this.IsOnLadder = true;
        }

        public void SetPlayerPosition(Vector3D position)
        {
            this.Position = position;
            CharacterBuilder.PositionAndOrientation = new VRage.MyPositionAndOrientation(Position, CharacterBuilder.PositionAndOrientation.Value.Forward, CharacterBuilder.PositionAndOrientation.Value.Up);
        }

        public void SetRelativeVelocity(MyCubeGrid relativeGrid)
        {
            CharacterBuilder.LinearVelocity = relativeGrid.Physics.LinearVelocity;
            CharacterBuilder.RelativeDampeningEntity = relativeGrid.EntityId;
        }

        public long GetIdentityID()
        {
            //Needs to be invoked on game thread

            IdentityID = MySession.Static.Players.TryGetIdentityId(SteamID);

            if (IdentityID == 0)
            {
                MyIdentity ID;

                if (Thread.CurrentThread == MyUtils.MainThread)
                {
                    //Waiting for the game thread from the game thread can only time out
                    ID = CreateIdentityForPlayer();
                }
                else
                {
                    Task<MyIdentity> Task = AsyncInvoke.InvokeAsync<MyIdentity>(CreateIdentityForPlayer);

                    if (!Task.Wait(3000))
                    {
                        return 0;
                    }

                    ID = Task.Result;
                }

                if (ID == null)
                    return 0;

                Log.Info($"Player {SteamID} has been created on this server with an ID {ID.IdentityId}");

                IdentityID = ID.IdentityId;
            }

            //Update id of this player
            long? NewOwnerID = IdentityID;
            if (CharacterBuilder != null)
            {
                CharacterBuilder.OwningPlayerIdentityId = NewOwnerID;

                foreach (var component in CharacterBuilder.ComponentContainer.Components)
                {
                    //Do i need this??

                }
            }


            return IdentityID;
        }

        public bool TryGetPlayerIdentity(out MyIdentity Identity)
        {
            MyPlayer.PlayerId ID = new MyPlayer.PlayerId(SteamID, 0);
            Identity = MySession.Static.Players.TryGetPlayerIdentity(ID);
            return Identity != null;
        }

        public void SetCharacterToolBar()
        {
            var toolbar = MySession.Static.Toolbars.TryGetPlayerToolbar(new MyPlayer.PlayerId(SteamID));
            if (toolbar != null)
            {
                CharacterToolBar = toolbar.GetObjectBuilder();
            }
        }

        public void UpdatePlayerToolBar()
        {
            MyPlayer.PlayerId TargetPlayer = new MyPlayer.PlayerId(SteamID);
            MySession.Static.Toolbars.RemovePlayerToolbar(TargetPlayer);
            MyToolbar HotBar = new MyToolbar(MyToolbarType.Character);
            HotBar.Init(CharacterToolBar, null, true);
            MySession.Static.Toolbars.AddPlayerToolbar(TargetPlayer, HotBar);

        }

        internal bool TryCreateCharacter(out MyCharacter character)
        {


            //Update character position
         
            character = MyEntities.CreateFromObjectBuilderAndAdd(CharacterBuilder, false) as MyCharacter;


            return character != null;
        }

        internal bool TrySpawnCharacter(out MyCharacter SpawnedCharacter)
        {
            //Verify that this is being invoked on game thread?
            SpawnedCharacter = null;

            try
            {
                if(!TryGetPlayerIdentity(out MyIdentity Identity))
                {
                    Log.Fatal($"Failed to spawn a character. IdentityNull");
                    return false;
                }

                //Clear any old characters
                GameUtils.ClearSavedCharacters(Identity);


                if (!TryCreateCharacter(out SpawnedCharacter))
                {
                    Log.Fatal($"Failed to spawn a character. CharacterNull: {SpawnedCharacter == null}");
                    return false;
                }


                //Spawn character
                MyPlayer.PlayerId ID = new MyPlayer.PlayerId(SteamID, 0);
                GameUtils.SpawnIntoCharacter(ID, SpawnedCharacter);
                return true;

            }catch(Exception ex)
            {
                Log.Fatal(ex);
                return false;
            }
        }

        internal MyIdentity CreateIdentityForPlayer()
        {

            //Same call the game makes for a player that joins. On synced servers this gives the player the same ID on every
            //server and tells the other servers about it. A random ID here made every server create its own identity.
            MyPlayer.PlayerId NewPlayerId = new MyPlayer.PlayerId(SteamID);
            MyIdentity NewPlayerIdentity = MySession.Static.Players.RespawnComponent.CreateNewIdentity(PlayerName, NewPlayerId, null);


            if (!Sandbox.Game.Multiplayer.Sync.Clients.TryGetClient(SteamID, out MyNetworkClient Client))
            {
                Client = Sandbox.Game.Multiplayer.Sync.Clients.AddClient(SteamID, PlayerName);
            }

            if (Client == null)
            {
                Log.Error($"Couldnt create client for {SteamID}!");
                return null;
            }

            MyPlayer myPlayer = Sandbox.Game.Multiplayer.Sync.Players.CreateNewPlayer(NewPlayerIdentity, NewPlayerId, PlayerName, true, true, true);



            IdentityID = NewPlayerIdentity.IdentityId;

            //Remove client after we added it
            Sandbox.Game.Multiplayer.Sync.Clients.RemoveClient(SteamID);

            Log.Error("CreatedNewPlayer!");

            return NewPlayerIdentity;
        }

        public void TeleportPlayerToPosition()
        {
            if (!TryGetPlayerIdentity(out MyIdentity Identity))
                return;

            MatrixD spawnMatrix = MatrixD.CreateWorld(Position);
            Identity.Character?.Teleport(spawnMatrix);
        }




        public static bool TryLookupIdentity(long oldEntityID, List<PlayerItem> players, out MyIdentity newIdentity)
        {
            newIdentity = null;
            foreach (var player in players)
            {
                //The character carries this server's identity once GetIdentityID has run, and the old server's before that
                if (player.IdentityID == oldEntityID || player.OldIdentityID == oldEntityID)
                {

                    long newID = player.GetIdentityID();
                    newIdentity = MySession.Static.Players.TryGetIdentity(newID);
                    return newIdentity != null;
                }
            }

            return false;
        }


        public PlayerItem() { }


    }
}
