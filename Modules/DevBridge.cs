#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

[HarmonyPatch(typeof(PassiveButtonManager), nameof(PassiveButtonManager.Update))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class DevBridge
{
    private const string InPath = "./TOHL_DATA/devcmd.txt";
    private const string OutPath = "./TOHL_DATA/devout.txt";
    private static float nextCheck;

    public static void Prefix()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.2f;
        if (!File.Exists(InPath)) return;
        string[] lines;
        try { lines = File.ReadAllLines(InPath); File.Delete(InPath); }
        catch { return; }
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { sb.AppendLine($"> {line}"); Run(line.Trim().Split(' ', 2), sb); }
            catch (Exception e) { sb.AppendLine("ERR " + e); }
        }
        try { File.AppendAllText(OutPath, sb.ToString()); } catch { }
    }

    private static PassiveButton[] Buttons()
        => UnityEngine.Object.FindObjectsOfType<PassiveButton>().Where(b => b && b.isActiveAndEnabled).ToArray();

    private static string PathOf(Transform t)
    {
        var s = t.name;
        for (int i = 0; i < 2 && t.parent; i++) { t = t.parent; s = t.name + "/" + s; }
        return s;
    }

    private static void Run(string[] a, StringBuilder sb)
    {
        switch (a[0])
        {
            case "buttons":
                foreach (var b in Buttons())
                {
                    var sp = Camera.main ? Camera.main.WorldToScreenPoint(b.transform.position) : Vector3.zero;
                    sb.AppendLine($"{PathOf(b.transform)} @({(int)sp.x},{Screen.height - (int)sp.y})");
                }
                break;
            case "press":
                {
                    var b = Buttons().FirstOrDefault(x => x.name == a[1]) ?? Buttons().FirstOrDefault(x => PathOf(x.transform).Contains(a[1]));
                    if (!b) { sb.AppendLine("NOTFOUND"); break; }
                    b.OnClick.Invoke();
                    sb.AppendLine("PRESSED " + PathOf(b.transform));
                    break;
                }
            case "click":
                {
                    var p = a[1].Split(' ');
                    var sp = new Vector3(float.Parse(p[0]), Screen.height - float.Parse(p[1]), 0f);
                    var cam = Camera.main;
                    var w = cam.ScreenToWorldPoint(sp);
                    var hit = Physics2D.OverlapPointAll(w).Select(c => c.GetComponent<PassiveButton>()).Where(x => x && x.isActiveAndEnabled && (!x.ClickMask || x.ClickMask.OverlapPoint(w))).FirstOrDefault();
                    if (!hit) { sb.AppendLine("NOHIT"); break; }
                    hit.OnClick.Invoke();
                    sb.AppendLine("CLICKED " + PathOf(hit.transform));
                    break;
                }
            case "pinmode":
                {
                    var p = a[1].Split(' ');
                    TownOfHostL.Modules.SpawnEditor.TohlSpawnEditor.SetMode(int.Parse(p[0]), int.Parse(p[1]));
                    sb.AppendLine("PINMODE " + TownOfHostL.Modules.SpawnEditor.TohlSpawnEditor.GetMode(int.Parse(p[0])));
                    break;
                }
            case "map":
                DleksMap.SetLobbyMap(GameOptionsManager.Instance.CurrentGameOptions, byte.Parse(a[1]));
                sb.AppendLine("MAP " + GameMap.Current);
                break;
            case "start":
                if (GameStartManager.InstanceExists) GameStartManager.Instance.BeginGame();
                sb.AppendLine("START");
                break;
            case "pos":
                sb.AppendLine($"POS {PlayerControl.LocalPlayer.transform.position}");
                break;
            case "tree":
                {
                    void Dump(Transform tr, int depth)
                    {
                        var comps = string.Join(",", tr.GetComponents<Component>().Select(x => x.GetIl2CppType().Name));
                        var sr = tr.GetComponent<SpriteRenderer>();
                        sb.AppendLine($"{new string(' ', depth * 2)}{tr.name} act={tr.gameObject.activeSelf} [{comps}]{(sr ? $" col={sr.color} sprite={(sr.sprite ? sr.sprite.name : "-")}" : "")}");
                        if (depth < 4) for (int i = 0; i < tr.childCount; i++) Dump(tr.GetChild(i), depth + 1);
                    }
                    if (AccountManager.InstanceExists) Dump(AccountManager.Instance.transform, 0);
                    break;
                }
            case "pins":
                TownOfHostL.Modules.SpawnEditor.SpawnPinEditor.SetOpen(a.Length < 2 || a[1] != "off");
                sb.AppendLine("PINS " + TownOfHostL.Modules.SpawnEditor.SpawnPinEditor.IsOpen);
                break;
            case "freeplay":
                AmongUsClient.Instance.TutorialMapId = int.Parse(a[1]);
                UnityEngine.SceneManagement.SceneManager.LoadScene("Tutorial");
                sb.AppendLine("FREEPLAY " + a[1]);
                break;
            case "rooms":
                if (!ShipStatus.Instance) { sb.AppendLine("NOSHIP"); break; }
                foreach (var r in ShipStatus.Instance.AllRooms)
                {
                    if (!r || !r.roomArea) continue;
                    var b = r.roomArea.bounds;
                    sb.AppendLine($"{r.RoomId} c=({b.center.x:F2},{b.center.y:F2}) min=({b.min.x:F2},{b.min.y:F2}) max=({b.max.x:F2},{b.max.y:F2})");
                }
                break;
            // メニューから LAN の部屋を立てる (ロビーの物を試す)
            case "hostlocal":
                {
                    var btn = UnityEngine.Object.FindObjectOfType<HostLocalGameButton>(true);
                    if (!btn) { sb.AppendLine("NOTFOUND"); break; }
                    for (var t = btn.transform; t; t = t.parent) t.gameObject.SetActive(true);
                    btn.NetworkMode = NetworkModes.LocalGame;
                    btn.OnClick();
                    sb.AppendLine("HOSTLOCAL");
                    break;
                }
            // 今の地域の公式サーバーに部屋を作る (「ゲームを作る」の画面の開始と同じ。HostLocalGameButton はいつもローカルになる)
            case "hostonline":
                {
                    var cgo = UnityEngine.Object.FindObjectOfType<CreateGameOptions>(true);
                    if (!cgo) { sb.AppendLine("NOTFOUND"); break; }
                    for (var t = cgo.transform; t; t = t.parent) t.gameObject.SetActive(true);
                    cgo.CoStartGame();
                    sb.AppendLine("HOSTONLINE " + ServerManager.Instance?.CurrentRegion?.Name);
                    break;
                }
            // 部屋を公開・非公開にする: public 1 / public 0
            case "public":
                {
                    var on = string.Join(" ", a.Skip(1)).Trim() != "0";
                    AmongUsClient.Instance.ChangeGamePublic(on);
                    sb.AppendLine($"PUBLIC {on} code={InnerNet.GameCode.IntToGameName(AmongUsClient.Instance.GameId)} mode={AmongUsClient.Instance.NetworkMode} state={AmongUsClient.Instance.GameState}");
                    break;
                }
            // 直近 1 秒に送った量 (Modules/Net/NetTraffic)
            case "traffic":
                sb.AppendLine($"TRAFFIC {TownOfHostL.Modules.Net.NetTraffic.LastSecondBytes}B {TownOfHostL.Modules.Net.NetTraffic.LastSecondPackets}pk ping={AmongUsClient.Instance.Ping}");
                break;
            case "net":
                sb.AppendLine($"NET mode={AmongUsClient.Instance.NetworkMode} state={AmongUsClient.Instance.GameState} connected={AmongUsClient.Instance.AmConnected} host={AmongUsClient.Instance.AmHost} public={AmongUsClient.Instance.IsGamePublic} code={InnerNet.GameCode.IntToGameName(AmongUsClient.Instance.GameId)} disc={AmongUsClient.Instance.LastDisconnectReason}");
                break;
            // TOHL が使う RPC を 1 つ送る (Modules/DevRpcTest)
            case "rpc":
                DevRpcTest.Run(string.Join(" ", a.Skip(1)), sb);
                break;
            // 更新があることにして、メニューの更新のボタンを出す: showupdate v9.9.9
            case "showupdate":
                ModUpdater.DebugShowUpdate(a.Length > 1 ? a[1] : "v9.9.9");
                sb.AppendLine("UPDATE SHOWN");
                break;
            // 運営からのお知らせの小窓を出す: notice 本文 / noticeclose で「閉じる」を押す / popup で出ているか
            case "notice":
                ModUpdater.ShowNotice(string.Join(" ", a.Skip(1)));
                sb.AppendLine("NOTICE SHOWN");
                break;
            case "noticeclose":
                {
                    var b = ModUpdater.InfoPopup ? ModUpdater.InfoPopup.transform.FindChild("ExitGame") : null;
                    if (b != null) b.GetComponent<PassiveButton>().OnClick.Invoke();
                    sb.AppendLine($"NOTICECLOSE button={(b != null ? b.gameObject.activeSelf.ToString() : "none")}");
                    break;
                }
            case "popup":
                {
                    var b = ModUpdater.InfoPopup ? ModUpdater.InfoPopup.transform.FindChild("ExitGame") : null;
                    sb.AppendLine($"POPUP active={(ModUpdater.InfoPopup ? ModUpdater.InfoPopup.gameObject.activeSelf : false)} button={(b != null && b.gameObject.activeSelf)} label={(b != null ? b.GetComponentInChildren<TMPro.TMP_Text>()?.text : "")}");
                    break;
                }
            // コードで部屋に入る (メニューの「コードを入力」と同じ道): joincode ABCDEF
            case "joincode":
                AmongUsClient.Instance.StartCoroutine(AmongUsClient.Instance.CoJoinOnlineGameFromCode(InnerNet.GameCode.GameNameToInt(a.Length > 1 ? a[1] : "AAAAAA")));
                sb.AppendLine("JOINCODE started");
                break;
            // チャットを閉じている時に上に出る知らせを、自分の発言として出す: chatnotify 本文 / 枠の掛かり方も返す
            case "chatnotify":
                {
                    var n = HudManager.Instance.Chat.chatNotification;
                    if (a.Length > 1)
                    {
                        n.gameObject.SetActive(true);
                        n.SetUp(PlayerControl.LocalPlayer, a[1]);
                    }
                    sb.AppendLine($"NOTIFY active={n.gameObject.activeInHierarchy} maskLayer={ChatNotification.maskLayer} name=[{n.playerNameText.text}] color=[{n.playerColorText.text}]");
                    foreach (var r in n.GetComponentsInChildren<SpriteRenderer>(true))
                        sb.AppendLine($"  {PathOf(r.transform)} mask={r.maskInteraction} layer={r.sortingLayerName}/{r.sortingOrder} on={r.enabled && r.gameObject.activeInHierarchy} spr={(r.sprite ? r.sprite.name : "-")}");
                    break;
                }
            // 鳴っている音の一覧 (分身で音楽が止まる件を調べる): audio
            case "audio":
                foreach (var src in UnityEngine.Object.FindObjectsOfType<AudioSource>())
                    if (src.isPlaying)
                        sb.AppendLine($"  {PathOf(src.transform)} clip={(src.clip ? src.clip.name : "-")} vol={src.volume:0.00} mute={src.mute} group={(src.outputAudioMixerGroup ? src.outputAudioMixerGroup.name : "-")}");
                sb.AppendLine("AUDIO");
                break;
            // 自分の名前の上に仮の二つ名を出す (見た目を試す): titletest 文字 / titletest (消す)
            case "titletest":
                TitleSystem.DebugTitle = a.Length > 1 ? string.Join(" ", a.Skip(1)) : null;
                sb.AppendLine($"TITLETEST {TitleSystem.DebugTitle}");
                break;
            // 地域の一覧と接続先: regions
            case "regions":
                foreach (var r in ServerManager.Instance.AvailableRegions)
                    sb.AppendLine($"REGION {r.Name} ping={r.PingServer} servers={string.Join(",", r.Servers.Select(x => x.Ip + ":" + x.Port))}{(r.Name == ServerManager.Instance.CurrentRegion?.Name ? " *" : "")}");
                break;
            // 版の番号に mod の印 (+25) を付けない: rawversion 1 / 0
            case "rawversion":
                Patches.ConstantsPatch.DebugRawVersion = string.Join(" ", a.Skip(1)).Trim() != "0";
                sb.AppendLine($"RAWVERSION {Patches.ConstantsPatch.DebugRawVersion} last={Patches.ConstantsPatch.LastBroadcastVersion} now={Constants.GetBroadcastVersion()}");
                break;
            // 地域を名前の一部で選ぶ: region North
            case "region":
                {
                    var want = string.Join(" ", a.Skip(1)).Trim();
                    var r = ServerManager.Instance.AvailableRegions.FirstOrDefault(x => x.Name.Contains(want, StringComparison.OrdinalIgnoreCase));
                    if (r == null) { sb.AppendLine("NOREGION"); break; }
                    ServerManager.Instance.SetRegion(r);
                    sb.AppendLine("REGION " + r.Name);
                    break;
                }
            // フリープレイの中にロビーの部屋を出す (ロビーの物の位置を試す)
            case "spawnlobby":
                {
                    var prefab = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<LobbyBehaviour>()).Select(o => o.TryCast<LobbyBehaviour>()).FirstOrDefault(o => o != null);
                    if (!prefab) { sb.AppendLine("NOPREFAB"); break; }
                    var lb = UnityEngine.Object.Instantiate(prefab);
                    LobbyBehaviour.Instance = lb;
                    lb.transform.position = new Vector3(40f, 0f, 0f);
                    sb.AppendLine($"SPAWNLOBBY at {lb.transform.position}");
                    break;
                }
            case "ready":
                sb.AppendLine($"AREA {ReadyCheck.AreaRect()} READY {string.Join(",", Main.AllPlayerControls.Where(p => ReadyCheck.IsReady(p.PlayerId)).Select(p => p.PlayerId))}");
                break;
            case "tp":
                {
                    var p = a[1].Split(' ');
                    PlayerControl.LocalPlayer.NetTransform.SnapTo(new Vector2(float.Parse(p[0]), float.Parse(p[1])));
                    sb.AppendLine("TP");
                    break;
                }
            case "hotkeys":
                ModHotkeys.ForceOpen = a.Length < 2 || a[1] != "off";
                foreach (var h in ModHotkeys.All) sb.AppendLine($"{h.Id} = {ModHotkeys.Format(h.Combos)}");
                sb.AppendLine("MAPPER " + ModHotkeys.PanelOpen);
                break;
            case "scanmask":
                sb.AppendLine("SCANMASK " + TownOfHostL.Modules.SpawnEditor.SpawnMask.ScanIfNeeded(true));
                break;
            case "snap":
                {
                    var p = a[1].Split(' ');
                    var ok = TownOfHostL.Modules.SpawnEditor.TohlSpawnEditor.TrySnap(new Vector2(float.Parse(p[0]), float.Parse(p[1])), out var r);
                    sb.AppendLine($"SNAP {ok} {r.x:F2} {r.y:F2}");
                    break;
                }
            case "spawnfile":
                SpawnEditorKit.SpawnStore.Load();
                foreach (var id in new[] { 0, 1, 2, 4, 5 })
                    foreach (var pt in SpawnEditorKit.SpawnStore.Library.Current.GetPoints(id, false) ?? new())
                        sb.AppendLine($"map{id} {pt.Name} {pt.X:F2} {pt.Y:F2}");
                break;
            case "mapclick":
                {
                    var p = a[1].Split(' ');
                    sb.AppendLine("MAPCLICK " + TownOfHostL.SettingsUI.SpawnMapView.ClickScreen(new Vector3(float.Parse(p[0]), Screen.height - float.Parse(p[1]), 0f)));
                    break;
                }
            case "chat":
                {
                    // チャット欄へ字を入れて送る (入力欄の字の判定も通す)
                    var chat = HudManager.Instance.Chat;
                    var area = chat.freeChatField.textArea;
                    ChatInput.SetText(area, a.Length > 1 ? a[1] : "", a.Length > 1 ? a[1].Length : 0);
                    sb.AppendLine("FIELD " + area.text);
                    chat.SendChat();
                    sb.AppendLine("SENT");
                    break;
                }
            case "dict":
                RoleDictionary.Toggle();
                sb.AppendLine("DICT");
                break;
            case "report":
                ReportWindow.Toggle();
                sb.AppendLine("REPORT " + ReportWindow.IsOpen);
                break;
            case "reporttext":
                ReportWindow.DevInsert(a.Length > 1 ? a[1].Replace("\\n", "\n") : "");
                sb.AppendLine("REPORTTEXT");
                break;
            case "reportact":
                sb.AppendLine("REPORTACT " + ReportWindow.DevAct(a.Length > 1 ? a[1] : ""));
                break;
            case "screenshot":
                {
                    var path = System.IO.Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "devshot.png");
                    ScreenCapture.CaptureScreenshot(path);
                    sb.AppendLine("SHOT " + path);
                    break;
                }
            case "find":
                foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>().Where(t => t.name.Contains(a[1])))
                    sb.AppendLine($"{PathOf(t)} active={t.gameObject.activeInHierarchy} pos={t.position}");
                break;
            // ---- フリープレイで役職を試す ----
            case "role":
                FreePlayRole.Become(Enum.Parse<CustomRoles>(a[1], true));
                sb.AppendLine($"ROLE {PlayerControl.LocalPlayer.GetCustomRole()}");
                break;
            case "players":
                foreach (var pc in Main.AllPlayerControls)
                    sb.AppendLine($"{pc.PlayerId} {pc.Data?.PlayerName} role={pc.GetCustomRole()} alive={pc.IsAlive()} pos=({pc.transform.position.x:F2},{pc.transform.position.y:F2}) kcd={(Main.AllPlayerKillCooldown.TryGetValue(pc.PlayerId, out var k) ? k : -1f)}");
                break;
            case "near":
                {
                    var t = Utils.GetPlayerById(byte.Parse(a[1]));
                    PlayerControl.LocalPlayer.NetTransform.SnapTo((Vector2)t.transform.position + new Vector2(0.3f, 0f));
                    sb.AppendLine("NEAR " + t.Data.PlayerName);
                    break;
                }
            case "kill":
                {
                    var t = Utils.GetPlayerById(byte.Parse(a[1]));
                    PlayerControl.LocalPlayer.CmdCheckMurder(t);
                    sb.AppendLine($"KILL {t.Data.PlayerName} alive={t.IsAlive()}");
                    break;
                }
            case "meeting":
                PlayerControl.LocalPlayer.CmdReportDeadBody(null);
                sb.AppendLine("MEETING");
                break;
            case "vote":
                {
                    // vote 投票する人 投票先 (253 = スキップ)
                    var p = a[1].Split(' ');
                    MeetingHud.Instance.CmdCastVote(byte.Parse(p[0]), byte.Parse(p[1]));
                    sb.AppendLine($"VOTE {p[0]} -> {p[1]}");
                    break;
                }
            case "ability":
                HudManager.Instance.AbilityButton.DoClick();
                sb.AppendLine("ABILITY");
                break;
            case "enable":
                {
                    // enable 役職 [確率] : 役職の設定を入れる (子の設定は親が切れていると切れた扱いになる)
                    var p = a[1].Split(' ');
                    var opt = Options.CustomRoleSpawnChances[Enum.Parse<CustomRoles>(p[0], true)];
                    opt.SetValue(p.Length > 1 ? int.Parse(p[1]) : 1, false);
                    sb.AppendLine($"ENABLE {p[0]} = {opt.GetInt()}");
                    break;
                }
            // opt 設定の名前 値 : 同じ名前の設定を全部その値にする (例: opt GuesserGuessMethod 1)
            case "opt":
                {
                    var p = a[1].Split(' ');
                    int n = 0;
                    foreach (var o in OptionItem.AllOptions.Where(o => o.Name == p[0])) { o.SetValue(int.Parse(p[1]), false); n++; }
                    sb.AppendLine($"OPT {p[0]} = {p[1]} ({n})");
                    break;
                }
            case "pet":
                // フリープレイは本編の状態がロビー (Joined) のままで入口が通らないので、役職へ直接渡す
                if (GameStates.IsFreePlay) (PlayerControl.LocalPlayer.GetRoleClass() as TownOfHostL.Roles.Core.Interfaces.IUsePetButton)?.OnPet();
                else PetAbility.Pressed(PlayerControl.LocalPlayer);
                sb.AppendLine($"PET self={PlayerControl.LocalPlayer.Data?.Role?.Role} kill={HudManager.Instance.KillButton.isActiveAndEnabled} prog={PlayerControl.LocalPlayer.GetRoleClass()?.GetProgressText()}");
                break;
            case "shieldtest":
                sb.AppendLine(TownOfHostL.Modules.Net.ChatShield.DebugSelfTest(a.Length > 1 && a[1].Trim() == "hold"));
                break;
            // 体の見え方: vis 0
            case "vis":
                {
                    var va = a[1].Trim().Split(' ');
                    var t = Utils.GetPlayerById(byte.Parse(va[0]));
                    if (va.Length > 1) t.Visible = va[1] == "1";
                    sb.AppendLine($"VIS layer={LayerMask.LayerToName(t.gameObject.layer)} visible={t.Visible} dead={t.Data?.IsDead} active={t.gameObject.activeSelf}");
                    break;
                }
            // 手元のチャット欄の書き込み (名前: 本文)
            case "chatlog":
                foreach (var b in HudManager.Instance.Chat.chatBubblePool.activeChildren)
                {
                    var cb = b.TryCast<ChatBubble>();
                    if (cb) sb.AppendLine("CHAT " + cb.NameText.text.Replace("\n", " ") + ": " + cb.TextArea.text.Replace("\n", " "));
                }
                sb.AppendLine("DEAD " + string.Join(",", GameData.Instance.AllPlayers.ToArray().Select(d => $"{d.PlayerId}:{d.IsDead}")));
                break;
            case "text":
                {
                    sb.AppendLine("NAME " + PlayerControl.LocalPlayer.cosmetics.nameText.text.Replace("\n", "\\n"));
                    if (a.Length > 1) sb.AppendLine("SEEN " + Utils.GetPlayerById(byte.Parse(a[1])).cosmetics.nameText.text.Replace("\n", "\\n"));
                    break;
                }
            case "readyauto":
                {
                    // readyauto 1 4 = 4 人全員が準備OK のふり / readyauto 0 4 = 外れたふり / readyauto off = やめる
                    var v = string.Join(" ", a.Skip(1)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (v[0] == "off") ReadyCheck.DebugEveryone = null;
                    else { ReadyCheck.DebugEveryone = v[0] == "1"; ReadyCheck.DebugCount = int.Parse(v[1]); }
                    sb.AppendLine($"READYAUTO {ReadyCheck.DebugEveryone} {(GameStartManager.InstanceExists ? GameStartManager.Instance.startState : "-")}");
                    break;
                }
            case "vset":
                // 本編の設定 (FloatOptionNames) を変える: vset KillCooldown 25
                {
                    var v = string.Join(" ", a.Skip(1)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    GameOptionsManager.Instance.CurrentGameOptions.SetFloat(Enum.Parse<AmongUs.GameOptions.FloatOptionNames>(v[0], true), float.Parse(v[1]));
                    sb.AppendLine("VSET " + v[0] + " " + v[1]);
                    break;
                }
            default:
                sb.AppendLine("UNKNOWN");
                break;
        }
    }
}
#endif
