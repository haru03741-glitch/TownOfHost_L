using AmongUs.GameOptions;

namespace TownOfHostL.Modules
{
    /// ホスト用に組んだ設定 (役職の視界・クール・会議中の暗転) は写しか、その後の差し替え先にだけ入る。
    public static class RoomOptions
    {
        public static bool Entered { get; private set; }
        static OptionBackupData saved;

        public static void Enter()
        {
            if (Entered || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            var gm = GameOptionsManager.Instance;
            var host = gm?.GameHostOptions;
            if (host == null) return;
            var current = gm.CurrentGameOptions;
            var source = current ?? host;
            if (source.Pointer != host.Pointer)
                Logger.Warn("試合に入る時の今の設定が部屋の設定の器と別の物でした。今の設定の写しで始めます", "RoomOptions");
            RepairVision(gm, host);
            if (source.Pointer != host.Pointer) RepairVision(gm, source);
            saved = new OptionBackupData(host);
            var work = gm.gameOptionsFactory.FromBytes(gm.gameOptionsFactory.ToBytes(source, false));
            if (work == null)
            {
                Logger.Warn("試合用の設定の写しを作れませんでした。部屋の設定の器のまま始めます", "RoomOptions");
                return;
            }
            Point(gm, work);
            Main.RealOptionsData = new OptionBackupData(work);
            Entered = true;
        }

        public static void Capture()
        {
            Enter();
            Main.RealOptionsData = new OptionBackupData(GameOptionsManager.Instance.CurrentGameOptions);
        }

        public static void Exit(string why)
        {
            if (!Entered) return;
            Entered = false;
            var gm = GameOptionsManager.Instance;
            try
            {
                var host = gm?.GameHostOptions;
                if (host != null)
                {
                    saved?.Restore(host);
                    Point(gm, host);
                }
            }
            catch (System.Exception ex) { Logger.Exception(ex, "RoomOptions.Exit"); }
            saved = null;
            GameOptionsSender.AllSenders.Clear();
            GameOptionsSender.AllSenders.Add(new NormalGameOptionsSender());
            Logger.Info($"部屋の設定へ戻した ({why})", "RoomOptions");
        }

        // 本編の画面で選べる視界は 0.25 から。0 以下は、試合の途中で抜けると会議中の暗転の値が部屋の設定として
        // 保存されていた頃の名残なので、本編の初期値へ直して保存し直す (残すと、試合中に誰の姿も見えない)
        static void RepairVision(GameOptionsManager gm, IGameOptions host)
        {
            bool fixedAny = false;
            if (host.TryGetFloat(FloatOptionNames.CrewLightMod, out var crew) && crew <= 0f) { host.SetFloat(FloatOptionNames.CrewLightMod, 1f); fixedAny = true; }
            if (host.TryGetFloat(FloatOptionNames.ImpostorLightMod, out var imp) && imp <= 0f) { host.SetFloat(FloatOptionNames.ImpostorLightMod, 1.5f); fixedAny = true; }
            if (!fixedAny) return;
            Logger.Warn($"部屋の設定の視界が 0 だったので初期値へ直した (クルー {crew} → {host.GetFloat(FloatOptionNames.CrewLightMod)}・インポスター {imp} → {host.GetFloat(FloatOptionNames.ImpostorLightMod)})", "RoomOptions");
            try
            {
                if (host.GameMode == GameModes.HideNSeek) gm.SaveHideNSeekHostOptions();
                else gm.SaveNormalHostOptions();
            }
            catch (System.Exception ex) { Logger.Exception(ex, "RoomOptions.RepairVision"); }
        }

        static IGameOptions hnsKept, normalKept;

        /// かくれんぼの会議の間だけ、今の設定を通常の物 (写し) にする。会議の長さは通常モードの設定、マップ・視界・速さ・言語は部屋の物。
        public static void EnterHnsMeeting()
        {
            var gm = GameOptionsManager.Instance;
            if (hnsKept != null) return;
            var hns = gm.CurrentGameOptions;
            var normal = gm.currentNormalGameOptions.Cast<IGameOptions>();
            var work = gm.gameOptionsFactory.FromBytes(gm.gameOptionsFactory.ToBytes(normal, false));
            SettingsUI.VanillaGame.KeepRoomLanguage(work, hns);
            work.SetByte(ByteOptionNames.MapId, hns.MapId);
            work.SetInt(Int32OptionNames.MaxPlayers, hns.MaxPlayers);
            foreach (var name in new[] { FloatOptionNames.CrewLightMod, FloatOptionNames.ImpostorLightMod, FloatOptionNames.PlayerSpeedMod })
                if (hns.TryGetFloat(name, out var value)) work.SetFloat(name, value);
            hnsKept = hns;
            normalKept = normal;
            gm.CurrentGameOptions = work;
        }

        public static void LeaveHnsMeeting()
        {
            if (hnsKept == null) return;
            var gm = GameOptionsManager.Instance;
            // 通常モードの設定の器も写しに替わっているので、元の器を戻してからかくれんぼへ戻す
            gm.CurrentGameOptions = normalKept;
            gm.CurrentGameOptions = hnsKept;
            hnsKept = normalKept = null;
        }

        static void Point(GameOptionsManager gm, IGameOptions opt)
        {
            gm.CurrentGameOptions = opt;
            if (GameManager.Instance && GameManager.Instance.LogicOptions != null)
                GameManager.Instance.LogicOptions.SetGameOptions(opt);
        }
    }
}
