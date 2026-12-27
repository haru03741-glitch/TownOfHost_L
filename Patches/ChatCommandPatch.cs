using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Assets.CoreScripts;
using HarmonyLib;
using Hazel;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Madmate;
using static TownOfHostL.Translator;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.SendChat))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ChatCommands
    {
        private static Dictionary<CustomRoles, string> roleCommands;

        /// <summary>打った文を語に分ける (全角の空白でも区切り、続いた空白は 1 つにまとめる)。空なら [""]</summary>
        public static string[] SplitArgs(string text)
        {
            var a = (text ?? "").Trim().Split(new[] { ' ', '\u3000' }, StringSplitOptions.RemoveEmptyEntries);
            return a.Length > 0 ? a : new[] { "" };
        }

        /// <summary>
        /// 先頭の /cmd を外す。/cmd は本編のサーバーが送った人とホストにしか届けない書き方で、付けると他の人に見えない。
        /// 「/cmd n」「/cmd /n」のどちらも「/n」にする。外したら true
        /// </summary>
        public static bool StripCmd(ref string[] args)
        {
            if (args.Length < 2 || !args[0].Equals("/cmd", StringComparison.OrdinalIgnoreCase)) return false;
            args = args.Skip(1).ToArray();
            if (!args[0].StartsWith('/')) args[0] = "/" + args[0];
            return true;
        }

        public static bool Prefix(ChatController __instance)
        {
            if (__instance.freeChatField.textArea.text == "") return __instance.quickChatField.Visible;
            __instance.timeSinceLastMessage = 3f;
            var text = __instance.freeChatField.textArea.text;
            // /link と二つ名の引換コードは入力の履歴にもログにも残さない (履歴は Remember の中で外す)
            ChatInput.Remember(text);
            string[] args = SplitArgs(text);
            Main.isChatCommand = true;
            // Webhook の URL には鍵が入っているのでログに残さない
            Logger.Info(text.Contains("/webhook ", StringComparison.OrdinalIgnoreCase) ? "/webhook ***" : Modules.WebLink.ForLog(text), "SendChat");
            Modules.TrollReport.OnChat(PlayerControl.LocalPlayer, text);

            if (StripCmd(ref args)) text = string.Join(" ", args);

            var tag = !PlayerControl.LocalPlayer.Data.IsDead ? "SendChatHost" : "SendChatDeadHost";
            if (text.StartsWith("試合結果:") || text.StartsWith("キル履歴:")) tag = "SendSystemChat";
            VoiceReader.ReadHost(text, tag);

            // モードだけのコマンド (本編のかくれんぼの /h など) は、通常のコマンドの表より先に見る
            if (AmongUsClient.Instance.AmHost && TownOfHostL.Core.Modes.ModeCatalog.Current.TryRunCommand(PlayerControl.LocalPlayer, args))
            {
                Main.isChatCommand = false;
                __instance.freeChatField.textArea.Clear();
                return false;
            }
            var command = ChatCommandTable.FindLive(args[0]);
            // ホストでない時、ホストで動くコマンドは /cmd を付けて送る (付けると他の人に見えない)
            if (!AmongUsClient.Instance.AmHost && command?.Local == null)
            {
                Main.isChatCommand = false;
                if (command?.Remote != null && !__instance.freeChatField.textArea.text.StartsWith("/cmd", StringComparison.OrdinalIgnoreCase))
                {
                    var cmdText = $"/cmd {text}";
                    ChatInput.SetText(__instance.freeChatField.textArea, cmdText, cmdText.Length);
                }
                return true;
            }
            if (command == null && FirstMeetingChatBlock.ShouldBlock(text))
            {
                Main.isChatCommand = false;
                __instance.freeChatField.textArea.Clear();
                FirstMeetingChatBlock.ShowLocalNotice();
                return false;
            }
            // センダーが相手を選んだ後の次の一言は、その相手だけに送る
            if (AmongUsClient.Instance.AmHost && command == null && !text.TrimStart().StartsWith('/') && TrySendPrivately(PlayerControl.LocalPlayer, text))
            {
                Main.isChatCommand = false;
                __instance.freeChatField.textArea.Clear();
                return false;
            }
            if (AmongUsClient.Instance.AmHost && command == null) ChatPushOut.Record(PlayerControl.LocalPlayer, text);
            if (AmongUsClient.Instance.AmHost && command == null) Modules.LobbyPoll.TryVote(PlayerControl.LocalPlayer, text);
            if (AmongUsClient.Instance.AmHost && command == null && !text.TrimStart().StartsWith('/'))
            {
                Modules.Net.VcBotLink.OnChat(PlayerControl.LocalPlayer, text);
                TownOfHostL.Roles.Impostor.NgWorder.OnChat(PlayerControl.LocalPlayer, text);
                PortedRole.NotifyChat(PlayerControl.LocalPlayer);
            }

            // 自分の画面だけで動くコマンド (ホストでなくても使える) と、ホストの処理
            return !RunTyped(__instance, command, args);
        }
        public static void SendCustomChat(string SendName, string command, string name, PlayerControl sender = null)
        {
            Logger.Info($"SendCustomChat SendName: {SendName}, command: {command}, name: {name} sender: {sender?.name}", "SendCustomChat");

            if (sender == null)
                sender = PlayerControl.LocalPlayer;

            const int MaxLength = 320;
            const int MaxLines = 13;


            if (command.Length <= MaxLength &&
                (command.Split("\n")?.Count() ?? 0) <= MaxLines)
            {
                SendChunk(SendName, command, name, sender);
                return;
            }

            foreach (var chunk in SplitChatTextPreserveFormatting(command, MaxLength, MaxLines))
            {
                if (!string.IsNullOrWhiteSpace(chunk))
                    SendChunk(SendName, chunk, name, sender);
            }
        }

        private static IEnumerable<string> SplitChatTextPreserveFormatting(
            string text, int maxLength, int maxLines)
        {
            var lines = text.Split("\n");
            var activeTags = new List<(string Name, string Tag)>();

            var chunkLines = new List<string>();
            List<(string Name, string Tag)> chunkStartTags = null;

            foreach (var line in lines)
            {
                var lineStartTags = new List<(string Name, string Tag)>(activeTags);
                var nextActiveTags = UpdateActiveTags(activeTags, line);

                if (chunkLines.Count == 0)
                {
                    chunkStartTags = lineStartTags;
                }

                string candidateBody = string.Join("\n", chunkLines.Append(line));
                string candidateText =
                    BuildOpeningTags(chunkStartTags) +
                    candidateBody +
                    BuildClosingTags(nextActiveTags);

                bool exceeds =
                    chunkLines.Count > 0 &&
                    (candidateText.Length > maxLength ||
                     chunkLines.Count + 1 > maxLines);

                if (exceeds)
                {
                    var previousActiveTags = activeTags;
                    string previousBody = string.Join("\n", chunkLines);

                    yield return
                        BuildOpeningTags(chunkStartTags) +
                        previousBody +
                        BuildClosingTags(previousActiveTags);

                    chunkLines.Clear();
                    chunkStartTags = lineStartTags;
                }

                chunkLines.Add(line);
                activeTags = nextActiveTags;
            }

            if (chunkLines.Count > 0)
            {
                yield return
                    BuildOpeningTags(chunkStartTags) +
                    string.Join("\n", chunkLines) +
                    BuildClosingTags(activeTags);
            }
        }

        private static List<(string Name, string Tag)> UpdateActiveTags(
            List<(string Name, string Tag)> activeTags,
            string line)
        {
            var result = new List<(string Name, string Tag)>(activeTags);

            foreach (Match match in Regex.Matches(line, @"<(/?)([A-Za-z][A-Za-z0-9_-]*)(?:\s*[^>]*)?>"))
            {
                string name = match.Groups[2].Value.ToLowerInvariant();


                if (match.Value.EndsWith("/>") ||
                    name is "br" or "brk" or "sprite" or "quad" or "space")
                    continue;

                if (match.Groups[1].Success && match.Groups[1].Value == "/")
                {
                    for (int i = result.Count - 1; i >= 0; i--)
                    {
                        if (result[i].Name == name)
                        {
                            result.RemoveAt(i);
                            break;
                        }
                    }
                }
                else
                {
                    result.Add((name, match.Value));
                }
            }

            return result;
        }

        private static string BuildOpeningTags(List<(string Name, string Tag)> tags)
            => string.Concat(tags.Select(x => x.Tag));

        private static string BuildClosingTags(List<(string Name, string Tag)> tags)
            => string.Concat(tags.AsEnumerable().Reverse().Select(x => $"</{x.Name}>"));

        private static void SendChunk(string SendName, string text, string name, PlayerControl sender)
        {
            if (TownOfHostL.Core.ChatSenderName.SplitsBroadcast())
            {
                // 戻す名前が人によって違う間は、宛先ごとに送る
                foreach (var pc in Main.AllPlayerControls)
                {
                    if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
                    int cid = pc.GetClientId();
                    if (cid < 0) continue;
                    SendChunkTo(SendName, text, name, sender, pc, cid);
                }
            }
            else SendChunkTo(SendName, text, name, sender, null, -1);

            // 吹き出しの例外で、手元の名前が見出しのまま残らないように戻しは finally で行う
            sender.SetName(SendName);
            try { DestroyableSingleton<HudManager>.Instance.Chat.AddChat(sender, text); }
            finally { sender.SetName(name); }
        }
        private static void SendChunkTo(string SendName, string text, string name, PlayerControl sender, PlayerControl seer, int clientId)
        {
            var crs = CustomRpcSender.Create("AllSend", SendOption.Reliable);
            var restoreName = GameStates.IsInGame ? TownOfHostL.Core.ChatSenderName.RestoreFor(sender, seer) : name;

            crs.AutoStartRpc(sender.NetId, (byte)RpcCalls.SetName, clientId)
                .Write(sender.Data.NetId)
                .Write(SendName)
                .EndRpc()
                .AutoStartRpc(sender.NetId, (byte)RpcCalls.SendChat, clientId)
                .Write(text)
                .EndRpc()
                .AutoStartRpc(sender.NetId, (byte)RpcCalls.SetName, clientId)
                .Write(sender.Data.NetId)
                .Write(restoreName)
                .EndRpc()
                .SendMessage();
            TownOfHostL.Core.ChatSenderName.Restored(sender, restoreName, clientId);
        }

        // 全員へ同じ名前を一時的に見せた後、見る人ごとの名前へ戻す。記録を捨てて NotifyRoles に全員分を組み直させる
        internal static void ForgetNotifiedNames(PlayerControl player)
        {
            if (player == null || !AmongUsClient.Instance.AmHost || Main.LastNotifyNames == null) return;
            foreach (var seer in Main.AllPlayerControls)
                Main.LastNotifyNames[(player.PlayerId, seer.PlayerId)] = null;
            if (GameStates.IsInGame) Utils.NotifyRoles();
        }

        /// <summary>
        /// /sr (/setrole) [ID] 役職: ロビーでは次の試合の役職を予約し、フリープレイの試合中はその場で変える。ID の代わりに名前でもよく、省くと自分 (ホスト専用)。/sr list で一覧、/sr clear で解除 (ロビーだけ)。
        /// 返事はホストの画面にだけ出す (予約した役職を他の人に見せない)。
        /// </summary>
        internal static void SelectRolesCommand(string[] args)
        {
            static void Reply(string text) => HostNote.Post(text);
            // 分からない時は、番号と名前の一覧も一緒に出す
            static void ReplyWithIds(string text) => Reply(text + "\n" + GetString("Message.SelectRolesIdHeader") + "\n" + ChatCommandTable.PlayerIdList());

            // フリープレイの試合中は、次の試合の予約ではなく、その場で役職を変える
            bool freePlay = GameStates.IsFreePlay;
            if (!GameStates.IsLobby && !freePlay)
            {
                Reply(GetString("Message.SelectRolesLobbyOnly"));
                return;
            }
            if (freePlay && !Modules.FreePlayRole.Available)
            {
                Reply(GetString("Message.SelectRolesFreePlayWait"));
                return;
            }

            if (!freePlay && args.Length >= 2 && String.Compare(args[1], "clear", true) == 0)
            {
                Modules.SelectRoles.Clear();
                Reply(GetString("Message.SelectRolesCleared"));
                return;
            }
            if (!freePlay && args.Length == 2 && String.Compare(args[1], "list", true) == 0)
            {
                var lines = Modules.SelectRoles.Reserved
                    .Select(p => (pc: Utils.GetPlayerById(p.Key), role: p.Value))
                    .Where(p => p.pc != null)
                    .Select(p => $"{p.pc.PlayerId}: {p.pc.GetPlainName()}: {Utils.ColorString(Utils.GetRoleColor(p.role), Utils.GetRoleName(p.role))}");
                var text = string.Join('\n', lines);
                Reply(text == "" ? GetString("Message.SelectRolesNone") : text);
                return;
            }
            if (args.Length < 2)
            {
                ReplyWithIds(GetString(freePlay ? "Message.SelectRolesFreePlayUsage" : "Message.SelectRolesUsage"));
                return;
            }

            // 相手は番号 (ID) か名前。省くと自分 (/sr シェリフ)。
            // 数字でない時は、最後の語を役職・その前を名前として探し、当たる人がいなければ全部を役職として自分に付ける
            PlayerControl target;
            string roleArg;
            if (args.Length >= 3 && byte.TryParse(args[1], out var id))
            {
                target = Utils.GetPlayerById(id);
                roleArg = string.Join(" ", args[2..]);
                if (target == null)
                {
                    ReplyWithIds(string.Format(GetString("Message.SelectRolesNoPlayer"), args[1]));
                    return;
                }
            }
            else
            {
                var nameArg = args.Length >= 3 ? string.Join(" ", args[1..^1]) : "";
                target = nameArg != "" ? FindPlayer(nameArg) : null;
                roleArg = target != null ? args[^1] : string.Join(" ", args[1..]);
                if (target == null)
                {
                    target = PlayerControl.LocalPlayer;
                    // 名前のつもりで打った語が役職にも当たらない時は、相手が見つからなかったと返す
                    if (nameArg != "" && !TryGetRoleByName(roleArg, out _, out _))
                    {
                        ReplyWithIds(string.Format(GetString("Message.SelectRolesNoPlayer"), nameArg));
                        return;
                    }
                }
            }

            if (!TryGetRoleByName(roleArg, out var role, out var candidates))
            {
                Reply(candidates.Count > 1
                    ? string.Format(GetString("Message.RoleAmbiguous"), roleArg, RoleCandidates(candidates))
                    : string.Format(GetString("Message.SelectRolesNoRole"), roleArg));
                return;
            }
            if (role.IsAddOn() || role.IsSpectator())
            {
                Reply(string.Format(GetString("Message.SelectRolesNotMainRole"), Utils.GetRoleName(role)));
                return;
            }

            var roleText = Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));
            if (freePlay)
            {
                Reply(Modules.FreePlayRole.Become(role, target)
                    ? string.Format(GetString("Message.SelectRolesFreePlaySet"), target.GetPlainName(), roleText)
                    : string.Format(GetString("Message.SelectRolesFreePlayFailed"), roleText));
                return;
            }
            Modules.SelectRoles.Set(target.PlayerId, role);
            Reply(string.Format(GetString("Message.SelectRolesSet"), target.GetPlainName(), roleText));
        }
        /// <summary>
        /// 名前でプレイヤーを探す。完全に一致する人を先に見て、無ければ名前の一部が 1 人だけに当たる時にその人を返す。
        /// <paramref name="exactOnly"/> なら部分一致は使わない。
        /// </summary>
        internal static PlayerControl FindPlayer(string name, bool exactOnly = false)
        {
            var exact = Main.AllPlayerControls.FirstOrDefault(pc => String.Compare(RealName(pc), name, true) == 0);
            if (exact != null || exactOnly) return exact;
            var partial = Main.AllPlayerControls.Where(pc => RealName(pc)?.Contains(name, StringComparison.OrdinalIgnoreCase) == true).Take(2).ToList();
            return partial.Count == 1 ? partial[0] : null;
        }

        // 試合中、ホストの手元の Data.PlayerName はホストから見た表示に書き換わっているので、本当の名前で探す
        private static string RealName(PlayerControl pc) => pc?.GetPlainName();

        /// <summary>
        /// /kick 相手・/ban 相手: 相手は ID の数字か名前 (/ban は名前の完全一致だけ)。BAN は本編の BAN と同じく BanList に残る (ClientPatch の KickPlayer の前置き)。
        /// 返事はホストの画面にだけ出す。
        /// </summary>
        internal static void KickCommand(string[] args, bool ban, PlayerControl by = null)
        {
            void Reply(string text)
            {
                HostNote.Post(text);
                if (by != null && !by.AmOwner) Utils.SendMessageAutoSplit(text, true, sendTo: by.PlayerId);
            }
            if (args.Length < 2)
            {
                Reply(GetString(ban ? "Message.BanUsage" : "Message.KickUsage"));
                return;
            }
            var arg = string.Join(" ", args[1..]);
            var target = byte.TryParse(arg, out var id) ? Utils.GetPlayerById(id) : null;
            target ??= FindPlayer(arg, exactOnly: ban);
            if (target == null || target.AmOwner)
            {
                Reply(string.Format(GetString("Message.SelectRolesNoPlayer"), arg));
                return;
            }
            // モデレーターは自分や、自分と同じか上のモデレーターを追い出せない
            if (Modules.Moderators.Guards(target, by))
            {
                Reply(GetString("Moderator.CannotKickModerator"));
                return;
            }
            var client = target.GetClient();
            if (client == null)
            {
                Reply(string.Format(GetString("Message.SelectRolesNoPlayer"), arg));
                return;
            }
            Logger.Info($"{(ban ? "BAN" : "キック")}: {target.Data?.PlayerName}", "KickCommand");
            AmongUsClient.Instance.KickPlayer(client.Id, ban);
        }

        /// <summary>
        /// 入力に当たる役職を探す。名前はひらがな/カタカナ・全角/半角・大文字/小文字・長音や空白の違いを揃えて比べる (RoleSearch.Normalize)。
        /// 内部名・短縮名・表示名 (今の言語・日本語・英語)・別名 (スナ・砂など) のどれかと完全に一致する物があればそれだけ、
        /// 無ければ前方一致する物、それも無ければ表示名か内部名に入力を含む物をすべて返す (「波動砲」→ 波動砲シェリフ・波動砲ジャッカル)
        /// </summary>
        public static List<CustomRoles> FindRoles(string input)
        {
            InitRoleCommands();
            IEnumerable<string> Names(CustomRoles role)
            {
                var key = role.ToString();
                yield return key;
                if (!HasString(key)) yield break;
                yield return GetString(key);
                yield return GetString(key, SupportedLangs.Japanese);
                yield return GetString(key, SupportedLangs.English);
            }
            var candidates = roleCommands.Where(r => (int)r.Key >= 0 && RoleSet.Has(r.Key))
                .Select(r => (r.Key, Names(r.Key), (IEnumerable<string>)new[] { r.Value }));
            return RoleSearch.Find(input, candidates);
        }
        /// <summary>当たる役職が 1 つだけの時に true。<paramref name="candidates"/> には当たった物をすべて入れる</summary>
        public static bool TryGetRoleByName(string input, out CustomRoles role, out List<CustomRoles> candidates)
        {
            candidates = FindRoles(input);
            role = candidates.Count == 1 ? candidates[0] : CustomRoles.NotAssigned;
            return candidates.Count == 1;
        }
        public static bool TryGetRoleByName(string input, out CustomRoles role) => TryGetRoleByName(input, out role, out _);

        /// <summary>候補の役職の名前を色付きで並べる (多すぎる時は先頭だけ)</summary>
        internal static string RoleCandidates(List<CustomRoles> roles)
        {
            const int Max = 15;
            var text = string.Join(", ", roles.Take(Max).Select(r => Utils.ColorString(Utils.GetRoleColor(r), Utils.GetRoleName(r))));
            return roles.Count > Max ? text + ", …" : text;
        }
        public static void GetRolesInfo(string role, byte PlayerId = byte.MaxValue)
        {
            var found = FindRoles(role);
            if (found.Count == 1)
                Utils.ShowRoleInfoLong(found[0], PlayerId);
            else if (found.Count > 1)
                Utils.SendMessageAutoSplit(string.Format(GetString("Message.RoleAmbiguous"), role, RoleCandidates(found)), true, sendTo: PlayerId);
            else
                Utils.SendMessageAutoSplit(GetString("Message.HelpRoleNone"), true, sendTo: PlayerId);
        }
        private static void InitRoleCommands()
        {
            if (roleCommands == null)
            {
#pragma warning disable IDE0028  // Dictionary初期化の簡素化をしない
                roleCommands = new Dictionary<CustomRoles, string>();

                roleCommands.Add(CustomRoles.GM, "ゲームマスター");

                roleCommands.Add((CustomRoles)(-1), $"== {GetString("Impostor")} ==");  // 区切り用
                ConcatCommands(CustomRoleTypes.Impostor);

                roleCommands.Add((CustomRoles)(-2), $"== {GetString("Madmate")} ==");  // 区切り用
                ConcatCommands(CustomRoleTypes.Madmate);
                roleCommands.Add(CustomRoles.SKMadmate, "サイドキックマッドメイト");

                roleCommands.Add((CustomRoles)(-3), $"== {GetString("Crewmate")} ==");  // 区切り用
                ConcatCommands(CustomRoleTypes.Crewmate);

                roleCommands.Add((CustomRoles)(-4), $"== {GetString("Neutral")} ==");  // 区切り用
                ConcatCommands(CustomRoleTypes.Neutral);

                roleCommands.Add((CustomRoles)(-7), $"== {GetString("UnitRoles")} ==");  // 区切り用
                ConcatCommands(CustomRoleTypes.Unit);

                roleCommands.Add((CustomRoles)(-5), $"== {GetString("Addons")} ==");  // 区切り用
                foreach (var info in TownOfHostL.Roles.AddOns.AddOnList.All)
                    if (info.Role.AliasOf() == CustomRoles.NotAssigned)
                    roleCommands.TryAdd(info.Role, info.ChatCommand ?? "");  // 短縮名の無い物も表示名で引けるように入れる

                roleCommands.Add((CustomRoles)(-6), $"== {GetString("HideAndSeek")} ==");  // 区切り用
                roleCommands.Add(CustomRoles.HASFox, "hfo");
                roleCommands.Add(CustomRoles.HASTroll, "htr");
#pragma warning restore IDE0028
            }
        }
        private static void ConcatCommands(CustomRoleTypes roleType)
        {
            var roles = CustomRoleManager.AllRolesInfo.Values.Where(role => role.CustomRoleType == roleType);
            foreach (var role in roles)
            {
                // 別の役職の姿 (同じ名前) は入れない。入れると名前で引いた時に同じ名前が 2 つ当たる
                if (role.RoleName.AliasOf() != CustomRoles.NotAssigned) continue;
                // 短縮名の無い役職も表示名で引けるように入れる
                roleCommands[role.RoleName] = role.ChatCommand ?? "";
            }
        }
        // 客 1 人あたり、返事は ReplyInterval 秒に 1 回まで。連打の返事が溜まると、同じ宛先への送信が続いて公式サーバーに切られる恐れがある
        // (本編のかくれんぼの間のコマンドも同じ枠を使う)
        internal const float ReplyInterval = 2f;
        private static readonly Dictionary<byte, float> lastReplyAt = new();
        internal static bool TryTakeReplySlot(PlayerControl player)
        {
            if (player == null || player.AmOwner) return true;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (lastReplyAt.TryGetValue(player.PlayerId, out var last) && now - last < ReplyInterval) return false;
            lastReplyAt[player.PlayerId] = now;
            return true;
        }

        // ---- コマンドを動かす所 (通常モードと本編のかくれんぼで共通。権限・禁止の決まりをここだけに置く) ----

        /// <summary>
        /// ホスト (と TOHL を入れた人) が打ったコマンドを動かす: 自分の画面の処理 (Local) → ホストならホストの処理 (Host)。
        /// 動かしたら入力欄を空にして (取り消しの文があれば戻して) true。Main.isChatCommand はホストの処理の有無で残す
        /// </summary>
        internal static bool RunTyped(ChatController chat, ChatCommand command, string[] args)
        {
            var ctx = new ChatCommandContext(args, PlayerControl.LocalPlayer, chat);
            var local = command?.Local;
            // コマンドの例外で前置きが途中で止まり、入力欄の文字やコマンド中の旗が残らないよう囲う
            try { local?.Invoke(ctx); }
            catch (Exception ex) { Logger.Exception(ex, "ChatCommand.Local"); }
            bool canceled = local != null;
            Main.isChatCommand = local != null;
            if (AmongUsClient.Instance.AmHost)
            {
                var host = command?.Host;
                // コマンド 1 回の返事 (何通に分かれても) を、送信待ちの上限で途中から削らない
                try { using (Utils.OneReply()) host?.Invoke(ctx); }
                catch (Exception ex) { Logger.Exception(ex, "ChatCommand.Host"); }
                canceled |= host != null;
                Main.isChatCommand = host != null;
            }
            if (canceled)
            {
                Logger.Info("Command Canceled", "ChatCommand");
                chat.freeChatField.textArea.Clear();
                chat.freeChatField.textArea.SetText(ctx.CancelText);
            }
            return canceled;
        }

        /// <summary>
        /// モデレーターが打ったホストのコマンドを動かす。受けたら true。
        /// ホストがモデレーターに使わせないようにしたコマンドは断って true (誰でも使える形 (Remote) があれば false にしてそちらへ回す)
        /// </summary>
        internal static bool TryRunAsModerator(PlayerControl player, ChatCommand command, string[] args, string text)
        {
            if (command == null || !command.ForModerator || command.Host == null || !Modules.Moderators.Is(player)) return false;
            if (command.StoppedFor(player))
            {
                if (command.Remote != null) return false;
                Utils.SendMessageAutoSplit(GetString("Message.CommandRestricted"), true, sendTo: player.PlayerId);
                return true;
            }
            // ホストが選んだ人なので、返事の間隔の制限はかけない
            Logger.Info($"モデレーター {player.Data?.PlayerName}: {Modules.WebLink.ForLog(text)}", "Moderator");
            try { using (Utils.OneReply()) command.Host(new ChatCommandContext(args, player, null)); }
            catch (Exception ex) { Logger.Exception(ex, "Moderator"); }
            return true;
        }

        /// <summary>
        /// 他の人が打ったコマンドの、誰でも使える形 (Remote) を動かす (返事の枠を取った後に呼ぶ)。ホストが使えなくしたコマンドは断る。
        /// hintCmd: 見せたくないコマンドを /cmd 無しで打った人に、/cmd を付ける案内を先に送る
        /// </summary>
        internal static void RunRemote(PlayerControl player, ChatCommand command, string[] args, bool hintCmd = false)
        {
            if (command?.Remote == null) return;
            if (command.IsRestricted)
            {
                Utils.SendMessageAutoSplit(GetString("Message.CommandRestricted"), true, sendTo: player.PlayerId);
                return;
            }
            if (hintCmd) Utils.SendMessageAutoSplit(GetString("Message.UseCmdToHide"), true, sendTo: player.PlayerId);
            try { using (Utils.OneReply()) command.Remote(new ChatCommandContext(args, player, null)); }
            catch (Exception ex) { Logger.Exception(ex, "ChatCommand.Remote"); }
        }
        /// <summary>全員には見せず、決まった人にだけ届ける書き込みか (届けたら true)</summary>
        private static bool TrySendPrivately(PlayerControl player, string text) => player.GetRoleClass() switch
        {
            Sender sender when sender.TryIntercept(text) => true,
            TownOfHostL.Roles.Madmate.MadSender sender when sender.TryIntercept(text) => true,
            _ => TownOfHostL.Roles.Neutral.Monika.TrySendTrashChat(player, text),
        };

        public static void OnReceiveChat(PlayerControl player, string text)
        {
            if (player != null)
            {
                // 追放の画面の間は Data.IsDead が全員生存に書き換わっているので、本当の生死も見る
                var tag = !player.Data.IsDead && player.IsAlive() ? "SendChatAlive" : "SendChatDead";
                VoiceReader.Read(text, player, tag);
            }

            if (!AmongUsClient.Instance.AmHost) return;
            ChatPushOut.NoteChat(player);
            Modules.Net.NetTrace.OnChat(player, text);
            // 禁止語の回数はミュート中でも数える (ミュート中に荒らし続けても自動のキックが効くように)
            var guard = ChatGuard.OnChat(player, text);
            if (guard == ChatGuard.Result.Kicked) return;
            if (ChatMute.OnChat(player)) return;

            string[] args = SplitArgs(text);
            bool viaCmd = StripCmd(ref args);
            // モードだけのコマンド (本編のかくれんぼの /h など)。押し出しの控えと中継に入れる前に受ける。返事の間隔はモードの側で見る
            if (text.TrimStart().StartsWith('/') && TownOfHostL.Core.Modes.ModeCatalog.Current.TryRunCommand(player, args)) return;
            var command = ChatCommandTable.FindLive(args[0]);
            if (command == null && !viaCmd && !text.TrimStart().StartsWith('/') && TrySendPrivately(player, text))
            {
                ChatPushOut.PushOutForHiddenCommand(player);
                return;
            }
            // 初手会議のチャット無効化で、本編の客の画面の死亡扱いがまだ効いていない間の書き込みは押し出す (控えに入れない)
            bool pushedBlocked = command == null && FirstMeetingChatBlock.PushOutBeforeHiding(player, text);
            // 注意を受けた書き込み (禁止語など) は送り直さない
            if (command == null && guard == ChatGuard.Result.None && !pushedBlocked) ChatPushOut.Record(player, text);
            if (command == null && guard == ChatGuard.Result.None && !pushedBlocked && !viaCmd && !text.TrimStart().StartsWith('/')) Modules.Net.VcBotLink.OnChat(player, text);
            if (command == null && !pushedBlocked && !viaCmd && !text.TrimStart().StartsWith('/'))
            {
                TownOfHostL.Roles.Impostor.NgWorder.OnChat(player, text);
                PortedRole.NotifyChat(player);
            }
            // ロビーのコマンド隠しの間は、客同士の書き込みはホストにしか見えない。コマンドでない物だけ送り直す
            bool shielded = Modules.Net.ChatShield.Active;
            if (shielded && guard == ChatGuard.Result.None && !viaCmd && Modules.Net.ChatShield.ShouldRelay(text))
                Modules.Net.ChatShield.Relay(player, (byte)RpcCalls.SendChat, w => w.Write(text));

            // 見せたくないコマンドを /cmd 無しで送られた時は、本編がもう全員に配っているので、返事より先に空白で押し出す
            // (後に押し出すと、返事まで画面の上へ消える)。返事の間隔で止めた時も押し出す
            // 引換コードを打つ /title code も、コードが他の人に使われないよう押し出す
            bool hiddenCommand = command?.Remote != null && (command.Hidden || Modules.WebLink.IsSecret(text)) && !viaCmd;
            bool pushedOut = hiddenCommand && !shielded;
            if (pushedOut) ChatPushOut.PushOutForHiddenCommand(player);
            // 隠しの間も、会議で死んでいる本編の客には生きている人の書き込みがそのまま出るので、その人たちだけ押し出す
            else if (hiddenCommand) ChatPushOut.PushOutForHiddenCommand(player, Modules.Net.ChatShield.UnshieldedViewers(player));

            // ニムロッドの処刑の会議は通常モードの役職の物 (本編のかくれんぼの間は前の試合の印を見ない)
            bool isNimrodMeeting = TownOfHostL.Core.Modes.PatchBundleSet.StandardLive && (Nimrod.IsExecutionMeeting() || MadNimrod.IsExecutionMeeting());
            // モデレーターはホストの一部のコマンドを使える
            if (TryRunAsModerator(player, command, args, text)) return;
            // ロビーの投票中は、数字だけの発言を票にする
            if (Modules.LobbyPoll.TryVote(player, text)) return;
            // 返事をしない発言はここで終わる
            if (!isNimrodMeeting && !text.StartsWith("/")) return;
            if (!TryTakeReplySlot(player))
            {
                Logger.Info($"{player?.Data?.PlayerName} の発言は前の返事から {ReplyInterval} 秒以内なので返事をしません", "OnReceiveChat");
                return;
            }

            if (isNimrodMeeting)
            {
                if (text.Length > 0)
                {
                    Utils.SendMessageAutoSplit(GetString("Message.NowNimrodMeeting"),
                        true, $"<color={Utils.GetRoleColorCode(CustomRoles.Nimrod)}>{GetString("IsNimrodMeetingTitle")}</color>");
                }
            }

            RunRemote(player, command, args, hintCmd: pushedOut);
        }
    }
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ChatUpdatePatch
    {
        public static bool DoBlockChat = false;
        // 個別宛ての最短の間隔と、同じ相手へ続けて送る時の間隔 (同じ相手へ同じ種類の確実な送信を毎秒十数本続けると
        // 公式サーバーに切断されるので、同じ相手へは 1 秒に 3 本ほどまでにする)
        private const float DirectWait = 0.1f;
        private const float SameTargetWait = 0.3f;
        // 宛先ごとの最後に送った時刻 (宛先が交互に並んでも、同じ相手への間隔を守る)
        private static readonly Dictionary<byte, float> lastSentAt = new();
        private static readonly HashSet<byte> seenTargets = new();
        public static void Postfix(ChatController __instance)
        {
            if (!AmongUsClient.Instance.AmHost || Main.MessagesToSend.Count < 1) return;
            if (DoBlockChat) return;
            var player = PlayerControl.LocalPlayer;
            if (player == null) return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            // 先頭が同じ相手への間隔待ちでも、後ろの別の宛先 (全員宛てを含む) は先に送る。
            // 同じ宛先の中の順 (割った続きなど) は崩さないよう、宛先ごとに最初の 1 通だけを候補にする
            int index = -1;
            seenTargets.Clear();
            for (int i = 0; i < Main.MessagesToSend.Count; i++)
            {
                byte dest = Main.MessagesToSend[i].Item2;
                if (!seenTargets.Add(dest)) continue;
                float wait = dest == byte.MaxValue ? Main.MessageWait.Value : DirectWait;
                if (wait > __instance.timeSinceLastMessage) continue;
                if (dest != byte.MaxValue && lastSentAt.TryGetValue(dest, out var last) && now - last < SameTargetWait) continue;
                index = i;
                break;
            }
            if (index < 0) return;
            (string msg, byte sendTo, string title, bool custom) = Main.MessagesToSend[index];
            Main.MessagesToSend.RemoveAt(index);
            if (sendTo != byte.MaxValue) lastSentAt[sendTo] = now;
            __instance.timeSinceLastMessage = 0f;

            // custom は本文を見出しの名前に入れ、チャットは改行だけにする形
            if (custom)
            {
                title = msg;
                msg = "\n\n";
            }
            var target = sendTo == byte.MaxValue ? null : Utils.GetPlayerById(sendTo);
            if (sendTo != byte.MaxValue && target == null) return;
            // ホストの画面には自分の名前で足す (ホスト宛てはこれだけ。送信待ちの順番どおりに出す)
            if (target == null || target.AmOwner)
            {
                var name = player.Data.PlayerName;
                player.SetName(title);
                try { AddChatAsAlive(player, msg); }
                finally { player.SetName(name); }
                if (target != null) return;
            }
            Send(TownOfHostL.Core.ChatSenderName.Sender(), title, msg, sendTo, target == null ? -1 : target.GetClientId());
        }

        public static void SendCustomChat(string SendName, PlayerControl sender = null, byte sendTo = byte.MaxValue)
        {
            Logger.Info($"sendTo: {sendTo}", "SendCustomChat");
            var target = sendTo == byte.MaxValue ? null : Utils.GetPlayerById(sendTo);
            if (sendTo != byte.MaxValue && target == null) return;
            var host = PlayerControl.LocalPlayer;
            if (target == null || target.AmOwner)
            {
                var name = host.Data?.PlayerName;
                host.SetName(SendName);
                try { AddChatAsAlive(host, "\n\n"); }
                finally { host.SetName(name); }
                if (target != null) return;
            }
            Send(sender ?? TownOfHostL.Core.ChatSenderName.Sender(), SendName, "\n\n", sendTo, target == null ? -1 : target.GetClientId());
        }

        /// <summary>
        /// sender の名前を見出しに付け替えてチャットを 1 通送り、名前を戻す (1 パケット・確実な送信)。
        /// sender が死んでいる時 (生きている人が居なくてホストの名前で送る時) は宛先ごとに送り分ける
        /// </summary>
        private static void Send(PlayerControl sender, string title, string msg, byte sendTo, int clientId)
        {
            if (sender == null || sender.Data == null) return;
            // 1 人宛てで接続が引けない時に -1 のまま送ると、耳打ちや本人だけへの返事が全員に届く
            if (sendTo != byte.MaxValue && clientId < 0)
            {
                NoClientWarning.Report(Utils.GetPlayerById(sendTo), "ChatSend");
                return;
            }
            // 初手会議のチャットを止めている間は、本編の客の画面で本人以外が死亡扱い。借りた人の名前の知らせは見えないので、
            // 全員宛ては 1 人ずつに分け、生きている本編の客へは本人の名前で送る (コマンドの返事が出なかった)
            if ((FirstMeetingChatBlock.HidingForVanilla || Modules.Net.ChatShield.HidingInMeeting) && GameStates.IsMeeting)
            {
                if (sendTo == byte.MaxValue)
                {
                    foreach (var pc in Main.AllPlayerControls)
                    {
                        if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
                        int cid = pc.GetClientId();
                        if (cid < 0) continue;
                        Send(sender, title, msg, pc.PlayerId, cid);
                    }
                    return;
                }
                var to = Utils.GetPlayerById(sendTo);
                if (to != null && to.Data != null && !to.Data.IsDead && !to.IsModClient()) sender = to;
            }
            if (sendTo == byte.MaxValue && TownOfHostL.Core.ChatSenderName.SplitsBroadcast())
            {
                foreach (var pc in Main.AllPlayerControls)
                {
                    if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
                    int cid = pc.GetClientId();
                    if (cid < 0) continue;
                    Send(sender, title, msg, pc.PlayerId, cid);
                }
                return;
            }
            if (sender.Data.IsDead && GameStates.IsInGame)
            {
                SendMessageAsDeadSender(sender, msg, title, sendTo);
                return;
            }
            var writer = CustomRpcSender.Create("ChatSend", SendOption.Reliable);
            writer.StartMessage(clientId);
            writer.StartRpc(sender.NetId, (byte)RpcCalls.SetName)
                .Write(sender.Data.NetId)
                .Write(title)
                .EndRpc();
            writer.StartRpc(sender.NetId, (byte)RpcCalls.SendChat)
                .Write(msg)
                .EndRpc();
            var restoreName = TownOfHostL.Core.ChatSenderName.RestoreFor(sender, sendTo == byte.MaxValue ? null : Utils.GetPlayerById(sendTo));
            writer.StartRpc(sender.NetId, (byte)RpcCalls.SetName)
                .Write(sender.Data.NetId)
                .Write(restoreName)
                .EndRpc();
            writer.EndMessage();
            TownOfHostL.Core.ChatSenderName.CheckPacket(writer.stream, "ChatSend");
            writer.SendMessage();
            TownOfHostL.Core.ChatSenderName.Restored(sender, restoreName, clientId);
        }
        /// <summary>システムメッセージ (コマンドの返事など) を自分の画面に出している間。吹き出しを左に寄せる (ChatBubbleSetRightPatch)</summary>
        public static bool AddingSystem;
        private static void AddChatAsAlive(PlayerControl player, string msg)
        {
            var wasDead = player.Data.IsDead;
            if (wasDead) player.Data.IsDead = false;
            AddingSystem = true;
            // 吹き出しの例外で、死んだ人をホストの手元で生きたまま残さない
            try { DestroyableSingleton<HudManager>.Instance.Chat.AddChat(player, msg); }
            finally { AddingSystem = false; if (wasDead) player.Data.IsDead = true; }
        }
        private static void SendMessageAsDeadSender(PlayerControl sender, string msg, string title, byte sendTo)
        {
            var targets = sendTo == byte.MaxValue
                ? Main.AllPlayerControls.Where(pc => pc.PlayerId != sender.PlayerId && !pc.AmOwner)
                : new[] { Utils.GetPlayerById(sendTo) };

            GameDataSerializePatch.SerializeMessageCount++;
            var senderWasDead = sender.Data.IsDead;
            try
            {
                foreach (var target in targets)
                {
                    if (target == null) continue;
                    int targetClientId = target.GetClientId();
                    if (targetClientId == -1) continue;

                    var writer = CustomRpcSender.Create("DeadSenderChat", SendOption.Reliable);
                    writer.StartMessage(targetClientId);

                    if (target.IsAlive())
                    {
                        sender.Data.IsDead = false;
                        writer.stream.StartMessage(1);
                        writer.stream.WritePacked(sender.Data.NetId);
                        sender.Data.Serialize(writer.stream, false);
                        writer.stream.EndMessage();
                    }

                    writer.StartRpc(sender.NetId, (byte)RpcCalls.SetName)
                        .Write(sender.Data.NetId)
                        .Write(title)
                        .EndRpc();
                    writer.StartRpc(sender.NetId, (byte)RpcCalls.SendChat)
                        .Write(msg)
                        .EndRpc();
                    var restoreName = TownOfHostL.Core.ChatSenderName.RestoreFor(sender, target);
                    writer.StartRpc(sender.NetId, (byte)RpcCalls.SetName)
                        .Write(sender.Data.NetId)
                        .Write(restoreName)
                        .EndRpc();

                    if (target.IsAlive())
                    {
                        sender.Data.IsDead = true;
                        writer.stream.StartMessage(1);
                        writer.stream.WritePacked(sender.Data.NetId);
                        sender.Data.Serialize(writer.stream, false);
                        writer.stream.EndMessage();
                    }

                    writer.EndMessage();
                    TownOfHostL.Core.ChatSenderName.CheckPacket(writer.stream, "DeadSenderChat");
                    writer.SendMessage();
                    TownOfHostL.Core.ChatSenderName.Restored(sender, restoreName, targetClientId);
                }
            }
            finally
            {
                // 途中の例外で、死んだ送り手をホストの手元で生きたまま残さない
                if (sender.Data != null) sender.Data.IsDead = senderWasDead;
                GameDataSerializePatch.SerializeMessageCount--;
            }
        }
    }

    [HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class AddChatPatch
    {
        public static bool Prefix([HarmonyArgument(0)] PlayerControl sourcePlayer, string chatText)
        {
            if (chatText != null && chatText.TrimStart('\n', '\r', ' ').StartsWith("/cmd")) return false;
            // ホストの画面には、他の人が打ったコマンド (/cmd 無しも) を出さない。コマンドの処理は電文を受けた所 (OnReceiveChat) で走る
            if (chatText != null && sourcePlayer != null && !sourcePlayer.AmOwner && AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost
                && !TownOfHostL.Core.CustomNetObject.Is(sourcePlayer) && chatText.TrimStart().StartsWith('/')) return false;
            return true;
        }
        public static void Postfix(string chatText)
        {
            switch (chatText)
            {
                default:
                    break;
            }
            if (!AmongUsClient.Instance.AmHost) return;
        }
    }
    /// <summary>
    /// 客の画面では、他の人が /cmd 無しで打ったコマンドを出さない (ホストに届けば動く。他の人に見せない)。
    /// 客の間は Core の束だけが生きているので、ここも Core に置く。TOHL のホストの部屋 (握手済み) の時だけ
    /// </summary>
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat))]
    class GuestCommandHidePatch
    {
        public static bool Prefix([HarmonyArgument(0)] PlayerControl sourcePlayer, [HarmonyArgument(1)] string chatText)
        {
            try { return !IsOthersCommand(sourcePlayer, chatText); }
            catch { return true; }
        }

        public static bool IsOthersCommand(PlayerControl source, string text)
        {
            if (string.IsNullOrEmpty(text) || source == null || AmongUsClient.Instance == null || AmongUsClient.Instance.AmHost) return false;
            if (!Modules.Net.ModClientSync.IsLinked) return false;
            if (source.AmOwner || source.OwnerId == AmongUsClient.Instance.HostId) return false;
            // 冒頭が半角の / なら、知らないコマンド (打ち間違いなど) も含めて出さない (ホストの中継と同じ決まり)
            return text.TrimStart().StartsWith('/');
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSendChat))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class RpcSendChatPatch
    {
        static bool TrySendLobbyHostChat(PlayerControl player, string chatText)
        {
            if (player == null || !player.AmOwner || player.Data == null || chatText.StartsWith("/cmd")) return false;
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !GameStates.IsLobby || AmongUsClient.Instance.IsGameStarted) return false;
            var full = player.Data.PlayerName;
            var single = Utils.LobbyChatName(full);
            if (string.IsNullOrEmpty(single) || single == full) return false;
            try
            {
                var crs = CustomRpcSender.Create("LobbyHostChat", SendOption.Reliable);
                crs.AutoStartRpc(player.NetId, (byte)RpcCalls.SetName, -1)
                    .Write(player.Data.NetId)
                    .Write(single)
                    .EndRpc()
                    .AutoStartRpc(player.NetId, (byte)RpcCalls.SendChat, -1)
                    .Write(chatText)
                    .EndRpc()
                    .AutoStartRpc(player.NetId, (byte)RpcCalls.SetName, -1)
                    .Write(player.Data.NetId)
                    .Write(full)
                    .EndRpc()
                    .SendMessage();
            }
            catch (System.Exception ex)
            {
                Logger.Warn($"ロビーのホストの書き込みを 1 行の名前で送れなかった: {ex.Message}", nameof(RpcSendChatPatch));
                return false;
            }
            // 手元の吹き出しは ChatBubbleSetNamePatch が 1 行にする
            if (DestroyableSingleton<HudManager>.InstanceExists)
                DestroyableSingleton<HudManager>.Instance.Chat.AddChat(player, chatText);
            return true;
        }

        public static bool Prefix(PlayerControl __instance, string chatText, ref bool __result)
        {
            if (string.IsNullOrWhiteSpace(chatText))
            {
                __result = false;
                return false;
            }
            // リプレイに会議のチャットを控える (ホストが打った物。コマンドは控えない)
            if (__instance.AmOwner) Modules.ReplayRecorder.OnChat(__instance, chatText);

            // ロビーのホスト: 名前 (上のモードの行・下の版の行つき) を 1 行にしてから話し、戻す。
            // 本文の前に改行を足して名前の下へずらす形は、Mod の無い人の吹き出しでは名前の行が本文に重なって読みにくかった
            if (TrySendLobbyHostChat(__instance, chatText))
            {
                __result = true;
                return false;
            }
            // Adjust for local name line feeds (guard for nulls)
            var localName = PlayerControl.LocalPlayer != null ? PlayerControl.LocalPlayer.name : string.Empty;
            int return_count = 0;
            if (!string.IsNullOrEmpty(localName))
            {
                return_count = Modules.DevTag.StripGuest(localName).Count(x => x == '\n');
            }
            if (!chatText.StartsWith("/cmd"))
            {
                chatText = new StringBuilder(chatText).Insert(0, "\n", return_count).ToString();
            }

            // Local echo (safe guards)
            if (AmongUsClient.Instance != null && AmongUsClient.Instance.AmClient && DestroyableSingleton<HudManager>.InstanceExists)
            {
                DestroyableSingleton<HudManager>.Instance.Chat.AddChat(__instance, chatText);
            }

            // Optional telemetry (guard instance)
            try
            {
                if (chatText.IndexOf("who", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (DestroyableSingleton<UnityTelemetry>.InstanceExists) DestroyableSingleton<UnityTelemetry>.Instance.SendWho();
                }
            }
            catch { /* ignore telemetry issues */ }

            // Send chat RPC using public API
            try
            {
                var writer = AmongUsClient.Instance.StartRpcImmediately(__instance.NetId, (byte)RpcCalls.SendChat, SendOption.Reliable, -1);
                writer.Write(chatText);
                AmongUsClient.Instance.FinishRpcImmediately(writer);
                __result = true;
            }
            catch (System.Exception ex)
            {
                Logger.Error($"RpcSendChat failed: {ex.Message}", nameof(RpcSendChatPatch));
                __result = false;
            }
            return false;
        }
    }
}
