using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem.Linq;
using InnerNet;
using Mathf = UnityEngine.Mathf;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL.Modules
{
    public class PlayerGameOptionsSender : GameOptionsSender
    {
        public static void SetDirty(PlayerControl player) => SetDirty(player.PlayerId);
        public static void SetDirty(byte playerId) =>
            AllSenders.OfType<PlayerGameOptionsSender>()
            .Where(sender => sender.player.PlayerId == playerId)
            .ToList().ForEach(sender => sender.SetDirty());
        public static bool HasPending(byte playerId)
        {
            foreach (var sender in AllSenders)
                if (sender is PlayerGameOptionsSender p && p.player != null && p.player.PlayerId == playerId && p.IsDirty) return true;
            return false;
        }
        public static void SetDirtyToAll() =>
            AllSenders.OfType<PlayerGameOptionsSender>()
            .ToList().ForEach(sender => sender.SetDirty());

        private IGameOptions cachedGameOptions = null;
        public override IGameOptions BasedGameOptions =>
            Main.RealOptionsData.Restore(
                cachedGameOptions ??= new NormalGameOptionsV12(new UnityLogger().Cast<ILogger>()).Cast<IGameOptions>()
            );
        public override bool IsDirty { get; protected set; }

        public PlayerControl player;
        byte[] lastSent;
        bool skippedLastSend;
        float sentEngineerCooldown, sentShapeshifterCooldown, sentPhantomCooldown;
        bool hasSentCooldowns;
        float sentPhantomDuration = -1f;
        public float SentPhantomDuration => sentPhantomDuration;
        const float LockedAbilityCooldown = 255f;

        public float SentAbilityCooldown(RoleTypes role) => role switch
        {
            RoleTypes.Engineer => sentEngineerCooldown,
            RoleTypes.Shapeshifter => sentShapeshifterCooldown,
            RoleTypes.Phantom => sentPhantomCooldown,
            _ => 0f,
        };

        public PlayerGameOptionsSender(PlayerControl player)
        {
            this.player = player;
        }
        public void SetDirty() => IsDirty = true;
        public void SendRaw(IGameOptions opt) => SendBuiltOptions(opt);

        public override void SendGameOptions()
        {
            if (player != null && Flashlight.IsHolding(player.PlayerId)) return;
            var opt = BuildGameOptions();
            if (opt == null) return;
            float engineer = opt.GetFloat(FloatOptionNames.EngineerCooldown);
            float shapeshifter = opt.GetFloat(FloatOptionNames.ShapeshifterCooldown);
            float phantom = opt.GetFloat(FloatOptionNames.PhantomCooldown);
            bool unlocked = hasSentCooldowns
                && (Unlocks(sentEngineerCooldown, engineer) || Unlocks(sentShapeshifterCooldown, shapeshifter) || Unlocks(sentPhantomCooldown, phantom));
            sentEngineerCooldown = engineer;
            sentShapeshifterCooldown = shapeshifter;
            sentPhantomCooldown = phantom;
            sentPhantomDuration = opt.GetFloat(FloatOptionNames.PhantomDuration);
            hasSentCooldowns = true;
            if (player.AmOwner)
            {
                foreach (var com in GameManager.Instance.LogicComponents)
                {
                    if (com.TryCast<LogicOptions>(out var lo))
                    {
                        lo.SetGameOptions(opt);
                        lo.ClearDirtyFlag();
                    }
                }
                GameOptionsManager.Instance.CurrentGameOptions = opt;
            }
            else
            {
                SendBuiltOptions(opt);
                if (skippedLastSend) { hasSentCooldowns = false; return; }
            }
            if (unlocked) RestartAbilityCooldownAfterUnlock();
        }

        static bool Unlocks(float before, float after) => before >= LockedAbilityCooldown && after < LockedAbilityCooldown;

        // 設定が届いてから数え直す (RpcResetAbilityCooldown の sync と同じ待ち)。
        // 会議の窓 (呼ばれてから暗転対策の戻しまで) の間は送らない (会議明けに本編が数え直す)
        void RestartAbilityCooldownAfterUnlock()
        {
            if (!GameStates.IsInTask || GameStates.InMeetingWindow) return;
            var target = player;
            _ = new LateTask(() =>
            {
                if (!GameStates.IsInTask || GameStates.InMeetingWindow || target == null || !target.IsAlive()) return;
                target.RpcResetAbilityCooldown();
            }, 0.2f, "AbilityCooldown.Unlocked");
        }

        protected override bool ShouldSend(Il2CppStructArray<byte> optionArray)
        {
            int n = optionArray.Length;
            bool same = lastSent != null && lastSent.Length == n;
            if (same)
            {
                for (int i = 0; i < n; i++)
                    if (lastSent[i] != optionArray[i]) { same = false; break; }
            }
            return !same;
        }

        protected override void OnSent(Il2CppStructArray<byte> optionArray)
        {
            if (skippedLastSend) { lastSent = null; return; }
            int n = optionArray.Length;
            if (GameStates.IsMeeting) lastSent = null;
            else
            {
                if (lastSent == null || lastSent.Length != n) lastSent = new byte[n];
                for (int i = 0; i < n; i++) lastSent[i] = optionArray[i];
            }
        }

        public override string Describe() => player != null ? $"{player.PlayerId}" : "null";

        public static PlayerGameOptionsSender Of(byte playerId)
        {
            foreach (var s in AllSenders)
                if (s is PlayerGameOptionsSender ps && ps.player != null && ps.player.PlayerId == playerId) return ps;
            return null;
        }

        public Il2CppStructArray<byte> BuildBytes(System.Action<IGameOptions> tweak = null)
        {
            var opt = BuildGameOptions();
            if (opt == null) return null;
            tweak?.Invoke(opt);
            return Serialize(opt);
        }

        readonly System.Collections.Generic.List<(SystemTypes System, byte Amount)> carried = new();

        /// <summary>
        /// 本人宛ての UpdateSystem を、次に送る設定と同じパケットに載せる。
        /// 全員へのキルフラッシュは人数分のパケットが一度に出て、公式サーバーの送りすぎに寄るので、1 人あたりの本数を減らす。
        /// 設定が変わらない・止めている間など、載せる相手が出なければ単独で送る。
        /// </summary>
        public void Carry(SystemTypes system, params byte[] amounts)
        {
            foreach (var amount in amounts) carried.Add((system, amount));
            _ = new LateTask(FlushCarried, 0f, "");
        }

        void FlushCarried()
        {
            if (carried.Count == 0) return;
            if (!AmValid() || !ShipStatus.Instance) { carried.Clear(); return; }
            if (IsDirty && GameManager.Instance && !GameManagerWindow.InWindow && !Flashlight.IsHolding(player.PlayerId))
            {
                try { SendGameOptions(); }
                catch (System.Exception ex) { Logger.Error($"SendGameOptions ({Describe()}): {ex}", nameof(PlayerGameOptionsSender)); }
                finally { IsDirty = false; }
                if (carried.Count == 0) return;
            }
            if (player.LacksClient("UpdateSystem")) { carried.Clear(); return; }
            SendWithCarried(null);
        }

        void SendWithCarried(Il2CppStructArray<byte> optionArray)
        {
            var writer = MessageWriter.Get(SendOption.Reliable);
            writer.StartMessage(Tags.GameDataTo);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(player.GetClientId());
            if (ShipStatus.Instance)
            {
                foreach (var (system, amount) in carried)
                {
                    writer.StartMessage(2);
                    writer.WritePacked(ShipStatus.Instance.NetId);
                    writer.Write((byte)RpcCalls.UpdateSystem);
                    writer.Write((byte)system);
                    writer.WriteNetObject(player);
                    writer.Write(amount);
                    writer.EndMessage();
                }
            }
            carried.Clear();
            if (optionArray != null) WriteOptions(writer, optionArray);
            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
            writer.Recycle();
        }

        public static int WriteOptions(MessageWriter writer, Il2CppStructArray<byte> optionArray)
        {
            int n = 0;
            var components = GameManager.Instance.LogicComponents;
            for (byte i = 0; i < components.Count; i++)
            {
                if (!components[i].TryCast<LogicOptions>(out _)) continue;
                WriteOptionsData(writer, optionArray, i);
                n++;
            }
            return n;
        }

        public void NoteSent(Il2CppStructArray<byte> optionArray)
        {
            skippedLastSend = false;
            OnSent(optionArray);
        }

        public override void SendOptionsArray(Il2CppStructArray<byte> optionArray)
        {
            skippedLastSend = player.LacksClient("GameOptions");
            if (skippedLastSend) return;
            if (carried.Count > 0) { SendWithCarried(optionArray); return; }
            for (byte i = 0; i < GameManager.Instance.LogicComponents.Count; i++)
            {
                if (GameManager.Instance.LogicComponents[i].TryCast<LogicOptions>(out _))
                {
                    SendOptionsArray(optionArray, i, player.GetClientId());
                }
            }
        }
        public static void RemoveSender(byte playerId)
        {
            var sender = AllSenders.OfType<PlayerGameOptionsSender>()
            .FirstOrDefault(sender => sender.player != null && sender.player.PlayerId == playerId);
            if (sender == null) return;
            sender.player = null;
            AllSenders.Remove(sender);
        }
        public override IGameOptions BuildGameOptions()
        {
            if (Main.RealOptionsData == null)
            {
                RoomOptions.Capture();
            }

            var opt = BasedGameOptions;
            AURoleOptions.SetOpt(opt);
            if (Roles.Impostor.NormalViper.RoleInfo.IsEnable)
                AURoleOptions.ViperDissolveTime = Roles.Impostor.NormalViper.DissolveTime;
            if (DissolveKill.Overrides(player.PlayerId))
                AURoleOptions.ViperDissolveTime = DissolveKill.DissolveSeconds;
            var state = PlayerState.GetByPlayerId(player.PlayerId);
            opt.SetFloat(FloatOptionNames.CrewLightMod, Main.DefaultCrewmateVision);
            opt.SetFloat(FloatOptionNames.ImpostorLightMod, Main.DefaultImpostorVision);
            if (state != null)
                opt.SetInt(Int32OptionNames.NumEmergencyMeetings, Mathf.Clamp((int)state.NumberOfRemainingButtons, 0, 100));
            if (AmongUsClient.Instance && AmongUsClient.Instance.IsGameStarted)
            {
                try { opt.SetInt(Int32OptionNames.NumImpostors, Roles.RoleAssignManager.VanillaImpostorCount()); }
                catch (System.Exception ex) { Logger.Exception(ex, "VanillaImpostorCount"); }
            }

            CustomRoles role = player.GetCustomRole();
            switch (role.GetCustomRoleTypes())
            {
                case CustomRoleTypes.Impostor:
                    AURoleOptions.ShapeshifterCooldown = Options.DefaultShapeshiftCooldown.GetFloat();
                    break;
                case CustomRoleTypes.Madmate:
                    AURoleOptions.EngineerCooldown = Options.MadmateVentCooldown.GetFloat();
                    AURoleOptions.EngineerInVentMaxTime = Options.MadmateVentMaxTime.GetFloat();
                    if (Options.MadmateHasImpostorVision.GetBool())
                        opt.SetVision(true);
                    if (Options.MadmateCanSeeOtherVotes.GetBool())
                        opt.SetBool(BoolOptionNames.AnonymousVotes, false);
                    break;
            }
            if (role.IsCCCatRoles())
            {
                CatchCat.CatPlayer.ApplyGameOptions(player, opt);
            }

            if (OverrideKilldistance.TryGet(role, out int killDistance)) opt.SetInt(Int32OptionNames.KillDistance, killDistance);
            var roleClass = player.GetRoleClass();
            Modules.RoleMerge.Extra(player)?.ApplyGameOptions(opt);
            roleClass?.ApplyGameOptions(opt);
            GavelAbility.ApplyGameOptions(player);
            var noisemaker = Main.AllPlayerControls.FirstOrDefault(pc =>
                pc.GetCustomRole().GetRoleTypes() == RoleTypes.Noisemaker);
            try { noisemaker?.GetRoleClass()?.ApplyGameOptions(opt); }
            catch (System.Exception ex) { Logger.Exception(ex, "NoisemakerOptions"); }
            foreach (var subRole in player.GetCustomSubRoles())
                AddOnList.Get(subRole)?.ApplyGameOptions?.Invoke(player, opt);
            HamoMadmate.ApplyVision(player, opt);
            HamoModes.ApplyGameOptions(player, opt);
            Modules.Tuning.ApplyGameOptions(player, opt);
            Blinder.ApplyGameOptionsByOther(player.PlayerId, opt);
            Roles.Crewmate.LighthouseKeeper.ApplyGameOptionsByOther(player.PlayerId, opt);
            Streaming.Audience.ApplyGameOptions(player.PlayerId, opt);

            if (Main.AllPlayerKillCooldown.TryGetValue(player.PlayerId, out var killCooldown))
            {
                AURoleOptions.KillCooldown = Roles.Neutral.Ruler.ApplyKillCooldownRule(killCooldown);
            }

            AURoleOptions.PlayerSpeedMod = Mathf.Clamp(PlayerSpeed.Get(player.PlayerId), Main.MinSpeed, 3f);

            if (state != null) state.taskState.hasTasks = Utils.HasTasks(player.Data, false);
            if (GmOptions.IsGM(player) ? GmOptions.Get(GmOptions.CanSeeVotes) : !Options.GhostCantSeeOtherVotes.GetBool() && (player.Data.IsDead || !player.IsAlive()))
                opt.SetBool(BoolOptionNames.AnonymousVotes, false);
            if (Options.AdditionalEmergencyCooldown.GetBool() &&
                Options.AdditionalEmergencyCooldownThreshold.GetInt() <= Utils.AllAlivePlayersCount)
            {
                opt.SetInt(
                    Int32OptionNames.EmergencyCooldown,
                    Options.AdditionalEmergencyCooldownTime.GetInt());
            }
            if (Options.SyncButtonMode.GetBool() && Options.SyncedButtonCount.GetValue() <= Options.UsedButtonCount)
            {
                opt.SetInt(Int32OptionNames.EmergencyCooldown, 3600);
            }
            Roles.Ghost.GhostFloodlight.ApplyVision(player, opt);
            Roles.Neutral.Ruler.ApplyVisionRule(player, opt);
            Roles.Impostor.SmokeScreener.ApplyVisionByOther(player.PlayerId, opt);
            SnowMountain.ApplyGameOptions(player, opt);
            // 暗転 (キルの閃光・通報・ステルス) は、視界を書き換える役職や属性 (ライター・ブラインダー・サングラスなど) より後に書く
            if (state?.IsBlackOut == true)
            {
                opt.SetFloat(FloatOptionNames.CrewLightMod, 0f);
                opt.SetFloat(FloatOptionNames.ImpostorLightMod, 0f);
            }
            if (GameManagerWindow.IsDimmed(player.PlayerId) && state?.IsBlackOut != true)
            {
                opt.SetFloat(FloatOptionNames.CrewLightMod, GameManagerWindow.DimVision * GameManagerWindow.CrewLightCompensation());
                opt.SetFloat(FloatOptionNames.ImpostorLightMod, GameManagerWindow.DimVision);
            }
            MeetingTimeManager.ApplyGameOptions(opt);
            // 視界の値が決まった後 (暗転・会議の時間より後) に、懐中電灯の半径のずれを足す
            Flashlight.ApplyGameOptions(player, opt);

            IntroRolePage.ApplyGameOptions(player.PlayerId, opt);

            AURoleOptions.ShapeshifterCooldown = Mathf.Max(1f, AURoleOptions.ShapeshifterCooldown);
            AURoleOptions.ProtectionDurationSeconds = 0f;

            return opt;
        }

        public override bool AmValid()
        {
            return base.AmValid() && player != null && player.Data != null && !player.Data.Disconnected && Main.RealOptionsData != null;
        }
    }
}