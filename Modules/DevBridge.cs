#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx.Unity.IL2CPP.Utils.Collections;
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
    private static TMPro.TextMeshPro artText;
    private static readonly System.Collections.Generic.Dictionary<int, TownOfHostL.Core.CustomNetObject> cnoArts = new();
    private static readonly System.Collections.Generic.List<TownOfHostL.Core.CustomNetObject> cnoMany = new();

    public static void Prefix()
    {
        PerfProbe.Tick();
        if (stickyUnpeer) Unpeer();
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

    /// <summary>ダミーを、走る絵にしてから目的地まで動かす (動画の撮影用。ホストの画面だけ)</summary>
    private static System.Collections.IEnumerator Walk(PlayerControl pc, Vector2 to, float secs)
    {
        if (!pc) yield break;
        var from = (Vector2)pc.transform.position;
        pc.MyPhysics.FlipX = to.x < from.x;
        pc.MyPhysics.Animations.PlayRunAnimation();
        for (float t = 0; t < secs && pc; t += Time.deltaTime)
        {
            var v = Vector2.Lerp(from, to, t / secs);
            pc.transform.position = new Vector3(v.x, v.y, v.y / 1000f);
            yield return null;
        }
        if (!pc) yield break;
        pc.transform.position = new Vector3(to.x, to.y, to.y / 1000f);
        pc.MyPhysics.Animations.PlayIdleAnimation();
    }
    private static string PathOf(Transform t)
    {
        var s = t.name;
        for (int i = 0; i < 2 && t.parent; i++) { t = t.parent; s = t.name + "/" + s; }
        return s;
    }

    // unpeer の間、TOHL の客を本編の客として扱い続ける (客は版を送り直すので、毎フレーム外す)
    private static bool stickyUnpeer;
    private static void Unpeer()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !PlayerControl.LocalPlayer) return;
        var pf = typeof(TownOfHostL.Modules.Net.ModClientSync).GetField("peers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        (pf?.GetValue(null) as System.Collections.IDictionary)?.Clear();
        foreach (var id in Main.playerVersion.Keys.ToArray()) if (id != PlayerControl.LocalPlayer.PlayerId) Main.playerVersion.Remove(id);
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
            // cnoready : フリープレイ (イントロが無い) でも CNO を出せるよう、イントロが 60 秒前に明けたことにする
            case "cnoready":
                typeof(TownOfHostL.Core.CustomNetObject).GetField("introEndedAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .SetValue(null, (float?)(Time.realtimeSinceStartup - 60f));
                sb.AppendLine("CNO READY");
                break;
            // forcerole 役職 : 試合中 (フリープレイでなくても) 自分の役職を替える。試し用
            // aftermeet : 自分の役職の会議明けの処理だけを呼ぶ (試し用)
            case "aftermeet":
                PlayerControl.LocalPlayer.GetRoleClass()?.AfterMeetingTasks();
                sb.AppendLine("AFTERMEET");
                break;
            // setrole ID 役職 : 指定した人 (ダミーも) の役職を変える (試し用)
            case "setrole":
                {
                    var sp = a[1].Trim().Split(' ');
                    var who = Utils.GetPlayerById(byte.Parse(sp[0]));
                    var r2 = Enum.Parse<CustomRoles>(sp[1], true);
                    who.GetRoleClass()?.Dispose();
                    PlayerState.GetByPlayerId(who.PlayerId).SetMainRole(r2);
                    who.RpcSetRole(r2.GetRoleTypes(), true);
                    TownOfHostL.Roles.Core.CustomRoleManager.CreateInstance(r2, who);
                    who.GetRoleClass()?.OnSpawn(true);
                    who.ResetKillCooldown();
                    Utils.SyncAllSettings();
                    Utils.NotifyRoles(ForceLoop: true);
                    sb.AppendLine($"SETROLE {who.PlayerId} {who.GetCustomRole()} uses={who.GetRoleClass()?.UsesRemaining} kcd={(Main.AllPlayerKillCooldown.TryGetValue(who.PlayerId, out var kcd0) ? kcd0 : -1f)}");
                    break;
                }
            case "forcerole":
                {
                    var role = Enum.Parse<CustomRoles>(a[1].Trim(), true);
                    var pc = PlayerControl.LocalPlayer;
                    pc.GetRoleClass()?.Dispose();
                    PlayerState.GetByPlayerId(pc.PlayerId).SetMainRole(role);
                    pc.RpcSetRole(role.GetRoleTypes(), true);
                    TownOfHostL.Roles.Core.CustomRoleManager.CreateInstance(role, pc);
                    pc.GetRoleClass()?.OnSpawn(true);
                    pc.ResetKillCooldown();
                    Utils.SyncAllSettings();
                    Utils.NotifyRoles(ForceLoop: true);
                    sb.AppendLine($"FORCEROLE {pc.GetCustomRole()} type={pc.Data.RoleType}");
                    break;
                }
            // cd 秒 : 役職のボタン (ファントムなど) の待ちを変える
            case "cd":
                PlayerControl.LocalPlayer.RpcResetAbilityCooldown();
                PlayerControl.LocalPlayer.Data.Role.SetCooldown();
                HudManager.Instance.AbilityButton.SetCoolDown(0f, 1f);
                sb.AppendLine("CD");
                break;
            // cnoart [番号] [dx dy] : TOHL_DATA/art番号.txt の絵を、本物の CNO で自分から (dx, dy) の所に出す (2 回目からは絵を替えて動かす)。cnoart off で消す
            case "cnoart":
                {
                    var p = (a.Length > 1 ? a[1] : "0").Split(' ');
                    int slot = p[0] == "off" ? -1 : int.Parse(p[0]);
                    if (slot < 0) { foreach (var o in cnoArts.Values) o?.Despawn(); cnoArts.Clear(); sb.AppendLine("CNOART OFF"); break; }
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var off = p.Length > 2 ? new Vector2(float.Parse(p[1], inv), float.Parse(p[2], inv)) : new Vector2(2f, 0f);
                    var text = System.IO.File.ReadAllText($"./TOHL_DATA/art{slot}.txt").TrimEnd('\r', '\n').Replace("\\n", "\n");
                    var pos = (Vector2)PlayerControl.LocalPlayer.transform.position + off;
                    if (cnoArts.TryGetValue(slot, out var cno) && cno != null && !cno.IsGone) { cno.ChangeSprite(text); cno.MoveTo(pos); }
                    else cnoArts[slot] = TownOfHostL.Core.CustomNetObject.Create(text, pos, 7);
                    sb.AppendLine($"CNOART {slot} bytes={System.Text.Encoding.UTF8.GetByteCount(text)}");
                    break;
                }
            // cnomany N : 小さな絵の CNO を N 体、自分の周りに並べて作る (一度に作る)。cnomany move dx dy : 全部を一度に動かす。cnomany off : 全部を一度に消す
            case "cnomany":
                {
                    var p = (a.Length > 1 ? a[1] : "10").Split(' ');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (p[0] == "off")
                    {
                        foreach (var o in cnoMany) o?.Despawn();
                        sb.AppendLine($"CNOMANY OFF {cnoMany.Count}");
                        cnoMany.Clear();
                        break;
                    }
                    if (p[0] == "move")
                    {
                        var d = new Vector2(float.Parse(p[1], inv), float.Parse(p[2], inv));
                        foreach (var o in cnoMany) if (o != null && !o.IsGone) o.MoveTo(o.Position + d);
                        sb.AppendLine($"CNOMANY MOVE {cnoMany.Count}");
                        break;
                    }
                    int n = int.Parse(p[0]), made = 0;
                    var me = (Vector2)PlayerControl.LocalPlayer.transform.position;
                    string[] cols = { "ff4040", "40ff40", "4080ff", "ffff40", "ff40ff", "40ffff" };
                    for (int i = 0; i < n; i++)
                    {
                        int k = cnoMany.Count;
                        var pos = me + new Vector2((k % 10 - 4.5f) * 0.6f, (k / 10 - 3.5f) * 0.6f);
                        var art = $"<size=70%><alpha=#FF><mark=#{cols[k % cols.Length]}FF><alpha=#00>WW</mark>\n<alpha=#FF><mark=#{cols[k % cols.Length]}FF><alpha=#00>WW</mark>";
                        var o = TownOfHostL.Core.CustomNetObject.Create(art, pos);
                        if (o == null) break;
                        cnoMany.Add(o);
                        made++;
                    }
                    sb.AppendLine($"CNOMANY made={made} total={cnoMany.Count}");
                    break;
                }
            // cnoseat : 会議の後と同じ、全部の CNO の位置の送り直しを今起こす
            case "cnoseat":
                typeof(TownOfHostL.Core.CustomNetObject).GetField("seatFixAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .SetValue(null, 0f);
                sb.AppendLine("CNOSEAT");
                break;
            // cnostat : ホストの CNO の数と、出し終えた数
            case "cnostat":
                sb.AppendLine($"CNOSTAT many={cnoMany.Count} live={cnoMany.Count(o => o != null && o.IsLive)} waiting={cnoMany.Count(o => o != null && o.IsWaiting)} bodies={TownOfHostL.Core.CustomNetObject.Bodies.Count()}");
                break;
            // cnocount : 客の手元の CNO の数・絵が入った数・つながっているか
            case "cnocount":
                {
                    int total = 0, sprited = 0;
                    foreach (var pc in PlayerControl.AllPlayerControls)
                    {
                        if (!pc || pc.PlayerId < TownOfHostL.Core.CustomNetObject.MinPlayerId) continue;
                        total++;
                        var nt = pc.cosmetics ? pc.cosmetics.nameText : null;
                        if (nt && nt.text.StartsWith(TownOfHostL.Core.CustomNetObject.SpriteNamePrefix)) sprited++;
                    }
                    var cl = AmongUsClient.Instance;
                    sb.AppendLine($"CNOCOUNT total={total} sprited={sprited} state={(cl ? cl.GameState.ToString() : "-")} connected={(cl && cl.AmConnected)} players={PlayerControl.AllPlayerControls.Count}");
                    break;
                }
            // novabar 角度 番号 : ノヴァの棒 1 本の絵を TOHL_DATA/art番号.txt に書く (cnoart で出して見る)
            // findmember 名前 : Assembly-CSharp の中で、名前を含む型の中身 (欄・関数) を探す
            case "findmember":
                {
                    var key = a.Length > 1 ? a[1] : "";
                    foreach (var t in typeof(PlayerControl).Assembly.GetTypes())
                    {
                        try
                        {
                            foreach (var m in t.GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
                                if (m.Name.Contains(key) && !m.Name.StartsWith("NativeFieldInfoPtr") && !m.Name.StartsWith("NativeMethodInfoPtr")) sb.AppendLine($"{t.FullName} :: {m.MemberType} {m}");
                        }
                        catch { }
                    }
                    break;
                }
            // usedby 型 関数 : その関数を呼んでいる本編の関数 (XrefScanner)
            case "usedby":
                {
                    var p = (a.Length > 1 ? a[1] : "PlayerControl set_FlashlightAngle").Split(' ');
                    var t = typeof(PlayerControl).Assembly.GetType(p[0]);
                    foreach (var mb in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
                    {
                        if (mb.Name != p[1]) continue;
                        try
                        {
                            foreach (var x in Il2CppInterop.Common.XrefScans.XrefScanner.XrefScan(mb))
                            {
                                try
                                {
                                    if (x.Type != Il2CppInterop.Common.XrefScans.XrefType.Method) continue;
                                    var r = Il2CppInterop.Runtime.XrefScans.XrefInstanceExtensions.TryResolve(x);
                                    sb.AppendLine($"CALLS {(r == null ? "?" : r.DeclaringType?.FullName + "." + r.Name)}");
                                }
                                catch (Exception e) { sb.AppendLine("ERR1 " + e.Message); }
                            }
                        }
                        catch (Exception e) { sb.AppendLine("ERR " + e.GetType().Name + " " + e.Message + " " + e.StackTrace?.Split('\n')[0]); }
                    }
                    break;
                }
            // glyphs フォント名 : そのフォントの文字のうち、横長の物 (幅/高さ) を上から 15 個
            case "glyphs":
                {
                    var fname = a.Length > 1 ? a[1].Trim() : "Barlow-Black SDF";
                    var basePath = "Fonts & Materials/";
                    try { var pth = TMPro.TMP_Settings.defaultFontAssetPath; if (!string.IsNullOrEmpty(pth)) basePath = pth; } catch { }
                    var font = Resources.Load(basePath + fname, Il2CppInterop.Runtime.Il2CppType.Of<TMPro.TMP_FontAsset>())?.TryCast<TMPro.TMP_FontAsset>();
                    if (font == null) { sb.AppendLine("NOFONT"); break; }
                    var list = new System.Collections.Generic.List<(string, float, float, float)>();
                    foreach (var c in font.characterTable)
                    {
                        if (c?.glyph == null) continue;
                        var m = c.glyph.metrics;
                        if (m.height <= 0) continue;
                        list.Add(($"U+{c.unicode:X4}", m.width, m.height, m.width / m.height));
                    }
                    sb.AppendLine($"GLYPHS {font.characterTable.Count} fallback={font.fallbackFontAssetTable?.Count} mode={font.atlasPopulationMode}");
                    foreach (var ch in "-_—–―─━=~¯")
                    {
                        bool had = font.characterLookupTable.ContainsKey(ch);
                        bool add = had || font.HasCharacter(ch, false, true);
                        string info = "";
                        if (font.characterLookupTable.TryGetValue(ch, out var tc) && tc != null)
                        {
                            var gl = tc.glyph ?? (font.glyphLookupTable.TryGetValue(tc.glyphIndex, out var g2) ? g2 : null);
                            if (gl != null) info = $"w={gl.metrics.width} h={gl.metrics.height}";
                        }
                        sb.AppendLine($"U+{(int)ch:X4} had={had} add={add} {info}");
                    }
                    foreach (var g in list.OrderByDescending(x => x.Item4).Take(15)) sb.AppendLine($"{g.Item1} w={g.Item2} h={g.Item3} r={g.Item4:F2}");
                    break;
                }
            // flash : 自分の懐中電灯の向き
            case "flash":
                sb.AppendLine($"FLASH angle={PlayerControl.LocalPlayer.FlashlightAngle}");
                break;
            case "novabar":
                {
                    var p = (a.Length > 1 ? a[1] : "180 0").Split(' ');
                    var text = TownOfHostL.Roles.Impostor.NovaBeamTile.BarName(float.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture));
                    System.IO.File.WriteAllText($"./TOHL_DATA/art{(p.Length > 1 ? p[1] : "0")}.txt", text.Replace("\n", "\\n"));
                    sb.AppendLine($"NOVABAR bytes={System.Text.Encoding.UTF8.GetByteCount(text)} len={TownOfHostL.Roles.Impostor.NovaBeamTile.BarLength}");
                    break;
                }
            // artmax : ための絵の、いちばん長い時のバイト数 (CNO の上限は 600)
            case "artmax":
                foreach (var st in new[] { TownOfHostL.Core.ChargeAura.Style.Cannon, TownOfHostL.Core.ChargeAura.Style.Star })
                {
                    int max = 0;
                    for (int i = 0; i <= 40; i++)
                        for (int fr = 0; fr < 6; fr++)
                            foreach (var left in new[] { false, true })
                                max = Math.Max(max, System.Text.Encoding.UTF8.GetByteCount(TownOfHostL.Core.ChargeAura.Art(st, i / 40f, fr, left)));
                    sb.AppendLine($"ARTMAX {st} {max}");
                }
                break;
            // art 種類 [コマ] [ため具合] : CNO と同じ名前の文字で絵を自分の右に出す (種類: aura gate gatefire guide lock burst0..5 off)
            case "art":
                {
                    var p = (a.Length > 1 ? a[1] : "aura").Split(' ');
                    int f = p.Length > 1 ? int.Parse(p[1]) : 0;
                    float pr = p.Length > 2 ? float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) : 0.5f;
                    if (p[0] == "off") { if (artText) UnityEngine.Object.Destroy(artText.gameObject); sb.AppendLine("ART OFF"); break; }
                    string text = p[0] switch
                    {
                        "aura" => TownOfHostL.Core.ChargeAura.Art(TownOfHostL.Core.ChargeAura.Style.Cannon, pr, f, false),
                        "auraleft" => TownOfHostL.Core.ChargeAura.Art(TownOfHostL.Core.ChargeAura.Style.Cannon, pr, f, true),
                        "auranova" => TownOfHostL.Core.ChargeAura.Art(TownOfHostL.Core.ChargeAura.Style.Star, pr, f, false),
                        "gate" => TownOfHostL.Modules.HadouHoBeam.GateArt(pr, f),
                        "gatefire" => TownOfHostL.Modules.HadouHoBeam.GateFireArt(f),
                        "guide" => TownOfHostL.Roles.Impostor.NovaBeamTile.GuideName(false, "#FFB0C0"),
                        "lock" => TownOfHostL.Roles.Impostor.NovaBeamTile.GuideName(true, "#FFB0C0", f % 2 == 1),
                        "file" => System.IO.File.ReadAllText("./TOHL_DATA/art.txt").TrimEnd('\r', '\n').Replace("\\n", "\n"),
                        _ when p[0].StartsWith("burst") => TownOfHostL.Modules.DeathBurst.FramesOf(int.Parse(p[0][5..]))[f],
                        _ => p[0],
                    };
                    var src = PlayerControl.LocalPlayer.cosmetics.nameText;
                    if (!artText)
                    {
                        artText = UnityEngine.Object.Instantiate(src, null);
                        artText.name = "DevArt";
                    }
                    artText.transform.localScale = src.transform.lossyScale;
                    artText.transform.position = PlayerControl.LocalPlayer.transform.position + new Vector3(2f, 0f, -5f);
                    artText.text = text;
                    sb.AppendLine($"ART {p[0]} {f} {pr} bytes={System.Text.Encoding.UTF8.GetByteCount(text)}");
                    break;
                }
            // aura 秒 [#色] : ための光 (CNO) を自分に出す / aurastop で消す
            case "aura":
                {
                    var p = (a.Length > 1 ? a[1] : "4").Split(' ');
                    TownOfHostL.Core.ChargeAura.Start(PlayerControl.LocalPlayer, float.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), p.Length > 1 && p[1] == "star" ? TownOfHostL.Core.ChargeAura.Style.Star : TownOfHostL.Core.ChargeAura.Style.Cannon, p.Length > 2 ? p[2] == "left" : PlayerControl.LocalPlayer.cosmetics.FlipX, new Color(0.33f, 0.8f, 1f));
                    var allF = typeof(TownOfHostL.Core.CustomNetObject).GetField("all", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    var cnt = (allF?.GetValue(null) as System.Collections.ICollection)?.Count ?? -1;
                    sb.AppendLine($"AURA intask={GameStates.IsInTask} session={TownOfHostL.Core.GameSession.Current != null} host={AmongUsClient.Instance.AmHost} cno={cnt} name={PlayerControl.LocalPlayer.cosmetics.nameText.fontSize}");
                    break;
                }
            case "blastf":
                {
                    var bpar = (a.Length > 1 ? a[1] : "0").Split(' ');
                    int k = int.Parse(bpar[0]);
                    var (fr, drop) = DeathBurst.BlastFramesFor(1f);
                    var bp = (Vector2)PlayerControl.LocalPlayer.transform.position + new Vector2(3f, -drop);
                    TownOfHostL.Core.CnoBurst.Play(bp, new[] { fr[k] }, 4, 0.3f, 6f);
                    sb.AppendLine($"BLASTF {k} bytes={System.Text.Encoding.UTF8.GetByteCount(fr[k])}");
                    break;
                }
            case "blast":
                {
                    var bpar = (a.Length > 1 ? a[1] : "1").Split(' ');
                    float r = float.Parse(bpar[0], System.Globalization.CultureInfo.InvariantCulture);
                    float dx = bpar.Length > 1 ? float.Parse(bpar[1], System.Globalization.CultureInfo.InvariantCulture) : 2.5f;
                    var bp = (Vector2)PlayerControl.LocalPlayer.transform.position + new Vector2(dx, 0f);
                    DeathBurst.Blast(bp, r);
                    sb.AppendLine($"BLAST r={r} at {bp}");
                    break;
                }
            // rolefx 種類 [dx dy] : 役職の小さな演出 (RoleFx) を自分から (dx, dy) の所に出す。種類: bomb light alert splash push ice shield
            case "rolefx":
                {
                    var rp = a[1].Trim().Split(' ');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var at = (Vector2)PlayerControl.LocalPlayer.transform.position + (rp.Length > 2 ? new Vector2(float.Parse(rp[1], inv), float.Parse(rp[2], inv)) : new Vector2(2f, 0f));
                    bool ok = rp[0] switch
                    {
                        "bomb" => TownOfHostL.Core.RoleFx.Bomb(at),
                        "light" => TownOfHostL.Core.RoleFx.Light(at),
                        "alert" => TownOfHostL.Core.RoleFx.KillAlert(at, byte.MaxValue),
                        "splash" => TownOfHostL.Core.RoleFx.Splash(at),
                        "push" => TownOfHostL.Core.RoleFx.Push(at),
                        "ice" => TownOfHostL.Core.RoleFx.Ice(at),
                        "shield" => TownOfHostL.Core.RoleFx.Shield(at, byte.MaxValue),
                        _ => false,
                    };
                    sb.AppendLine($"ROLEFX {rp[0]} {ok} at {at}");
                    break;
                }
            // cnoinfo : 出ている CNO の絵の位置・体の位置・状態
            case "cnoinfo":
                {
                    foreach (var o in TownOfHostL.Core.CustomNetObject.Bodies)
                        sb.AppendLine($"CNO net={o.NetId} pos={o.Position} body={o.BodyPosition} live={o.IsLive} bodyLocal={(o.Body ? (Vector2)o.Body.transform.position : Vector2.zero)}");
                    break;
                }
            // unpeer : (ホスト) TOHL の客を本編の客として扱う (客の画面の確かめ用。覆いなど本編の客にだけ出す物を見る)
            case "unpeer":
                {
                    stickyUnpeer = !(a.Length > 1 && a[1].Trim() == "off");
                    Unpeer();
                    sb.AppendLine($"UNPEER peers={TownOfHostL.Modules.Net.ModClientSync.HasPeers}");
                    break;
                }
            // erasebody id : その人の死体を消す (DeadBodyEraser.Erase。覆いと死体の合わせ直しが動く)
            case "erasebody":
                TownOfHostL.Modules.DeadBodyEraser.Erase(byte.Parse(a[1].Trim()));
                sb.AppendLine("ERASEBODY " + a[1]);
                break;
            // decoy [dx dy] : 自分の分身 (DecoyClone) を出す
            case "decoy":
                {
                    var dp = (a.Length > 1 ? a[1] : "2 0").Trim().Split(' ');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var at = (Vector2)PlayerControl.LocalPlayer.transform.position + new Vector2(float.Parse(dp[0], inv), float.Parse(dp[1], inv));
                    var dc = TownOfHostL.Modules.DecoyClone.Create(PlayerControl.LocalPlayer, at);
                    sb.AppendLine($"DECOY {(dc != null)} at {at}");
                    break;
                }
            // zoom 大きさ : カメラを引く (幽霊のズームと同じ。3 で元に戻る)
            case "zoom":
                {
                    float z = float.Parse(a[1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                    Camera.main.orthographicSize = z;
                    if (HudManager.InstanceExists) HudManager.Instance.UICamera.orthographicSize = z;
                    sb.AppendLine("ZOOM " + z);
                    break;
                }
            // cnoview : 客の手元の CNO (PlayerId 100 以上) の体の位置・見え方・名前の文字の出る範囲
            case "cnoview":
                {
                    var me = PlayerControl.LocalPlayer ? (Vector2)PlayerControl.LocalPlayer.transform.position : Vector2.zero;
                    foreach (var pc in PlayerControl.AllPlayerControls)
                    {
                        if (!pc || pc.PlayerId < TownOfHostL.Core.CustomNetObject.MinPlayerId) continue;
                        var nt = pc.cosmetics ? pc.cosmetics.nameText : null;
                        var body = pc.cosmetics && pc.cosmetics.currentBodySprite != null ? pc.cosmetics.currentBodySprite.BodySprite : null;
                        string nb = "-";
                        if (nt) { var b = nt.textBounds; var c = nt.transform.TransformPoint(b.center); nb = $"({c.x:0.0},{c.y:0.0}) h={b.size.y * nt.transform.lossyScale.y:0.0}"; }
                        sb.AppendLine($"V id={pc.PlayerId} net={pc.NetId} body=({pc.transform.position.x:0.00},{pc.transform.position.y:0.00}) vis={pc.Visible} bodyOn={(body ? body.enabled && body.gameObject.activeInHierarchy : false)} col={(body ? body.color.ToString() : "-")} name={nb} me=({me.x:0.0},{me.y:0.0}) dead={pc.Data?.IsDead} txtOn={(nt ? nt.gameObject.activeInHierarchy && nt.enabled : false)} txtR={(nt && nt.renderer ? nt.renderer.enabled : false)} rends={string.Join("/", pc.GetComponentsInChildren<Renderer>(true).Select(x => (x.enabled ? "+" : "-") + x.name))} txtCol={(nt ? nt.color.ToString() : "-")} outfit={pc.CurrentOutfitType}/{pc.CurrentOutfit?.ColorId} txt={(nt ? (nt.text.Length > 90 ? nt.text[..90] : nt.text).Replace("\n", "\\n") : "-")}");
                    }
                    break;
                }
            case "aurastop":
                TownOfHostL.Core.ChargeAura.Stop(PlayerControl.LocalPlayer);
                sb.AppendLine("AURASTOP");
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
            // hostport 番号 : 22023 以外の番号でローカルの部屋を立てる (同じ PC で別のゲームが 22023 を使っている時の試験台用)
            case "hostport":
                {
                    ushort port = ushort.Parse(a[1].Trim());
                    var srv = DestroyableSingleton<InnerNet.InnerNetServer>.Instance;
                    srv.Port = port;
                    srv.StartAsLocalServer();
                    var c = AmongUsClient.Instance;
                    c.NetworkMode = NetworkModes.LocalGame;
                    c.SetEndpoint("127.0.0.1", port, false);
                    c.MainMenuScene = "MainMenu";
                    c.OnlineScene = "OnlineGame";
                    c.Connect(InnerNet.MatchMakerModes.HostAndClient, null);
                    sb.AppendLine("HOSTPORT " + port);
                    break;
                }
            // joinlocal [アドレス] [番号] : 同じ PC (か LAN) のローカルの部屋に客として入る (客の画面を確かめる試験台用)
            case "joinlocal":
                {
                    var jp = a.Length > 1 ? a[1].Trim().Split(' ') : Array.Empty<string>();
                    var addr = jp.Length > 0 && jp[0] != "" ? jp[0] : "127.0.0.1";
                    ushort port = jp.Length > 1 ? ushort.Parse(jp[1]) : (ushort)22023;
                    var c = AmongUsClient.Instance;
                    c.NetworkMode = NetworkModes.LocalGame;
                    c.GameId = 32;
                    c.SetEndpoint(addr, port, false);
                    c.MainMenuScene = "MainMenu";
                    c.OnlineScene = "OnlineGame";
                    c.Connect(InnerNet.MatchMakerModes.Client, null);
                    sb.AppendLine("JOINLOCAL " + addr);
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
            // dummy 人数 [名前,名前,...] : ローカルの部屋に、本編の練習用と同じダミーを出す (動画の撮影用)
            case "dummy":
                {
                    var p = a[1].Split(' ', 2);
                    var names = p.Length > 1 ? p[1].Split(',') : Array.Empty<string>();
                    int n = int.Parse(p[0]);
                    var basePos = (Vector2)PlayerControl.LocalPlayer.transform.position;
                    for (int i = 0; i < n; i++)
                    {
                        var pc = UnityEngine.Object.Instantiate(AmongUsClient.Instance.PlayerPrefab);
                        pc.PlayerId = (byte)GameData.Instance.GetAvailableId();
                        pc.isDummy = true;
                        var info = GameData.Instance.AddDummy(pc);
                        // データも部屋に流す (流さないと「不完全」のままで、試合の始めに本編が待ち続けて切れる)
                        if (info) { info.FriendCode = $"dummy{pc.PlayerId}#0000"; info.Puid = $"dummy{pc.PlayerId}"; }
                        if (info && info.NetId == 0) AmongUsClient.Instance.Spawn(info, -2, InnerNet.SpawnFlags.None);
                        AmongUsClient.Instance.Spawn(pc, -2, InnerNet.SpawnFlags.None);
                        var ang = i * Mathf.PI * 2f / n;
                        pc.transform.position = basePos + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang) * 0.6f) * 1.6f;
                        pc.GetComponent<DummyBehaviour>().enabled = true;
                        pc.NetTransform.enabled = false;
                        var name = i < names.Length ? names[i] : $"Player{pc.PlayerId}";
                        try { pc.RpcSetName(name); } catch (Exception ex) { sb.AppendLine("NAMEERR " + ex.Message); pc.SetName(name); }
                        try { pc.RpcSetColor((byte)((pc.PlayerId + 1) % 18)); } catch (Exception ex) { sb.AppendLine("COLORERR " + ex.Message); }
                        // 服が「未設定」のままだと、試合の始めに本編がそのデータを待ち続けて部屋が切れる
                        try { pc.RpcSetHat("hat_NoHat"); pc.RpcSetSkin("skin_None"); pc.RpcSetVisor("visor_EmptyVisor"); pc.RpcSetNamePlate("nameplate_NoPlate"); pc.RpcSetPet("pet_EmptyPet"); pc.RpcSetLevel((uint)(20 + i * 7)); }
                        catch (Exception ex) { sb.AppendLine("COSERR " + ex.Message); }
                        sb.AppendLine($"DUMMY {pc.PlayerId} {name}");
                    }
                    break;
                }
            // mistlepair a b : ヤドリギの組を a と b に付け替える (撮影用)
            case "mistlepair":
                {
                    var p = a[1].Split(' ');
                    var x = Utils.GetPlayerById(byte.Parse(p[0])); var y = Utils.GetPlayerById(byte.Parse(p[1]));
                    var t = typeof(TownOfHostL.Roles.AddOns.Common.Mistletoe);
                    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
                    var partners = (System.Collections.Generic.Dictionary<byte, byte>)t.GetField("partners", bf).GetValue(null);
                    foreach (var id in partners.Keys.ToArray()) PlayerState.GetByPlayerId(id).RemoveSubRole(CustomRoles.Mistletoe);
                    partners.Clear();
                    foreach (var pc in new[] { x, y }) TownOfHostL.Roles.AddOns.Common.LAddOnAssign.Give(pc, CustomRoles.Mistletoe, true);
                    partners[x.PlayerId] = y.PlayerId; partners[y.PlayerId] = x.PlayerId;
                    t.GetField("first", bf).SetValue(null, x.PlayerId);
                    t.GetMethod("Subscribe", bf).Invoke(null, null);
                    Utils.NotifyRoles(ForceLoop: true);
                    sb.AppendLine($"MISTLE {x.Data.PlayerName} & {y.Data.PlayerName}");
                    break;
                }
            // abortnow : 自動の廃村と同じ終わらせ方 (イントロの途中でも終わる)
            case "abortnow":
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Draw);
                GameManager.Instance.LogicFlow.CheckEndCriteria();
                sb.AppendLine("ABORTNOW");
                break;
            case "addsub":
                {
                    var p = a[1].Split(' ');
                    var pc = Utils.GetPlayerById(byte.Parse(p[0]));
                    PlayerState.GetByPlayerId(pc.PlayerId).SetSubRole((CustomRoles)System.Enum.Parse(typeof(CustomRoles), p[1]));
                    Utils.NotifyRoles(ForceLoop: true);
                    sb.AppendLine($"ADDSUB {pc.Data.PlayerName} {p[1]}");
                    break;
                }
            case "setfc":
                {
                    // setfc <id> <code>: 試験でフレンドコードを入れる (ローカル部屋は空になるため)
                    var p = a[1].Trim().Split(' ', 2);
                    var d = GameData.Instance.GetPlayerById(byte.Parse(p[0]));
                    d.FriendCode = p[1].Trim(); d.MarkDirty();
                    sb.AppendLine($"SETFC {d.PlayerId} {d.FriendCode}");
                    break;
                }
            case "fxdraw":
                {
                    // fxdraw <割合> <個数> <色> <名前>: 二つ名を引いた演出だけを出す (撮影用)
                    var p = a[1].Trim().Split(' ', 4);
                    var t = new TitleSystem.Title { Id = "dev", Name = p[3], Color = p[2], Count = int.Parse(p[1]), Chance = double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture) };
                    TitleSystem.Fx.PlayDraw(t);
                    sb.AppendLine($"FXDRAW {t.Name} {t.Chance}% x{t.Count}");
                    break;
                }
            case "fxtrade":
                {
                    // fxtrade <相手>: 交換が決まった演出だけを出す (撮影用)
                    var gave = new TitleSystem.Title { Id = "a", Name = "夜更かしの番人", Color = "#7fb0ff", Count = 2 };
                    var got = new TitleSystem.Title { Id = "b", Name = "金の羊", Color = "#ffd700", Count = 1 };
                    TitleSystem.Fx.PlayTrade(gave, got, a.Length > 1 ? a[1].Trim() : "たろう");
                    sb.AppendLine("FXTRADE");
                    break;
                }
            case "pdata":
                if (a.Length > 1 && a[1].Trim() == "fix")
                    foreach (var d in GameData.Instance.AllPlayers) if (d.ClientId < 0) { d.FriendCode = $"dummy{d.PlayerId}#0000"; d.Puid = $"dummy{d.PlayerId}"; d.MarkDirty(); }
                foreach (var d in GameData.Instance.AllPlayers)
                {
                    var o = d.DefaultOutfit;
                    sb.AppendLine($"PDATA {d.PlayerId} '{d.PlayerName}' inc={d.IsIncomplete} client={d.ClientId} color={o?.ColorId} hat={o?.HatId} skin={o?.SkinId} visor={o?.VisorId} plate={o?.NamePlateId} pet={o?.PetId} obj={(d.Object ? d.Object.NetId : 0)} net={d.NetId} friend='{d.FriendCode}' puid='{d.Puid}'");
                }
                break;
            // dpos id x y : ダミーを置く。dwalk id x y 秒 : ダミーを歩かせる
            case "dpos":
                {
                    var p = a[1].Split(' ');
                    var pc = Utils.GetPlayerById(byte.Parse(p[0]));
                    pc.transform.position = new Vector3(float.Parse(p[1]), float.Parse(p[2]), pc.transform.position.z);
                    sb.AppendLine("DPOS");
                    break;
                }
            case "dwalk":
                {
                    var p = a[1].Split(' ');
                    var pc = Utils.GetPlayerById(byte.Parse(p[0]));
                    var to = new Vector2(float.Parse(p[1]), float.Parse(p[2]));
                    var secs = p.Length > 3 ? float.Parse(p[3]) : 1.5f;
                    HudManager.Instance.StartCoroutine(Walk(pc, to, secs).WrapToIl2Cpp());
                    sb.AppendLine("DWALK");
                    break;
                }
            // dkill 誰が 誰を : ダミーにキルさせる (役職の判定を通す)
            case "dkill":
                {
                    var p = a[1].Split(' ');
                    var k = Utils.GetPlayerById(byte.Parse(p[0]));
                    var t = Utils.GetPlayerById(byte.Parse(p[1]));
                    k.CmdCheckMurder(t);
                    sb.AppendLine($"DKILL {k.Data.PlayerName} -> {t.Data.PlayerName} alive={t.IsAlive()}");
                    break;
                }
            // dchat id 文 : ダミーにチャットを書かせる
            case "dchat":
                {
                    var p = a[1].Split(' ', 2);
                    var pc = Utils.GetPlayerById(byte.Parse(p[0]));
                    HudManager.Instance.Chat.AddChat(pc, p[1]);
                    sb.AppendLine("DCHAT");
                    break;
                }
            // dreport id 死体のid : ダミーに通報させる。dmeeting id : ダミーに会議を開かせる
            case "dreport":
                {
                    var p = a[1].Split(' ');
                    var pc = Utils.GetPlayerById(byte.Parse(p[0]));
                    var body = p.Length > 1 ? Utils.GetPlayerById(byte.Parse(p[1]))?.Data : null;
                    pc.CmdReportDeadBody(body);
                    sb.AppendLine("DREPORT");
                    break;
                }
            case "ready":
                sb.AppendLine($"AREA {ReadyCheck.AreaRect()} READY {string.Join(",", Main.AllPlayerControls.Where(p => ReadyCheck.IsReady(p.PlayerId)).Select(p => p.PlayerId))}");
                break;
            // ventuse : いちばん近いベントへ飛んで、ふつうに使う (入れるかの試し用)
            case "ventuse":
                {
                    var me = PlayerControl.LocalPlayer;
                    var v = ShipStatus.Instance.AllVents.OrderBy(x => Vector2.Distance(x.transform.position, me.transform.position)).First();
                    me.NetTransform.SnapTo((Vector2)v.transform.position + new Vector2(0f, 0.2f));
                    v.CanUse(me.Data, out var canUse, out var couldUse);
                    sb.AppendLine($"VENT {v.Id} canUse={canUse} couldUse={couldUse} btn={HudManager.Instance.ImpostorVentButton.gameObject.activeSelf}");
                    if (canUse) v.Use();
                    break;
                }
            case "tp":
                {
                    var p = a[1].Split(' ');
                    PlayerControl.LocalPlayer.NetTransform.SnapTo(new Vector2(float.Parse(p[0]), float.Parse(p[1])));
                    sb.AppendLine("TP");
                    break;
                }
            // flip left|right : 自分の向きを変える
            case "flip":
                PlayerControl.LocalPlayer.MyPhysics.FlipX = a.Length > 1 && a[1] == "left";
                sb.AppendLine("FLIP");
                break;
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
            // donetask 個数 : 自分のタスクを前から終わらせる。tasks : 自分のタスクの様子
            case "donetask":
                {
                    int k = int.Parse(a[1].Trim());
                    foreach (var t in PlayerControl.LocalPlayer.Data.Tasks.ToArray())
                    {
                        if (k <= 0) break;
                        if (t.Complete) continue;
                        PlayerControl.LocalPlayer.RpcCompleteTask(t.Id); k--;
                    }
                    goto case "tasks";
                }
            case "tasks":
                {
                    var st = PlayerControl.LocalPlayer.GetPlayerTaskState();
                    sb.AppendLine($"TASKS state={st.CompletedTasksCount}/{st.AllTasksCount} list=" + string.Join(",", PlayerControl.LocalPlayer.Data.Tasks.ToArray().Select(t => $"{t.TypeId}{(t.Complete ? "*" : "")}")));
                    break;
                }
            // ptsteal 個数 [take] : 自分がプレゼント泥棒に盗まれた時と同じことを起こす
            case "ptsteal":
                {
                    var p = a[1].Split(' ');
                    sb.AppendLine("PTSTEAL " + TownOfHostL.Roles.Madmate.PresentThief.TestSteal(PlayerControl.LocalPlayer, int.Parse(p[0]), p.Length > 1 && p[1] == "take"));
                    break;
                }
            case "meeting":
                PlayerControl.LocalPlayer.CmdReportDeadBody(null);
                sb.AppendLine("MEETING");
                break;
            // 画面の投票欄を押したのと同じ道で選ぶ: uivote 0
            // /cmd を付けずにそのまま送る (Mod 無しの人が打ったのと同じ形): rawchat /h
            case "rawchat":
                PlayerControl.LocalPlayer.RpcSendChat(a[1]);
                sb.AppendLine("RAWCHAT " + a[1]);
                break;
            // 手元のチャット欄へ、id の人の書き込みとして出す: fakechat 2 /h
            case "fakechat":
                {
                    var v = a[1].Trim().Split(' ', 2);
                    var src = Utils.GetPlayerById(byte.Parse(v[0]));
                    var before = HudManager.Instance.Chat.chatBubblePool.activeChildren.Count;
                    HudManager.Instance.Chat.AddChat(src, v[1]);
                    sb.AppendLine($"FAKECHAT added={HudManager.Instance.Chat.chatBubblePool.activeChildren.Count - before} owner={src.OwnerId} host={AmongUsClient.Instance.HostId} hide={GuestCommandHidePatch.IsOthersCommand(src, v[1])} linked={Modules.Net.ModClientSync.IsLinked} bundles={TownOfHostL.Core.Modes.PatchBundleSet.Live}");
                    break;
                }
            case "uivote":
                {
                    var id = byte.Parse(a[1].Trim());
                    foreach (var area in MeetingHud.Instance.playerStates)
                    {
                        if ((byte)area.PlayerId != id) continue;
                        sb.AppendLine($"AREA amDead={area.AmDead} buttonsBefore={area.Buttons.activeSelf}");
                        area.Select();
                        sb.AppendLine($"AREA buttonsAfter={area.Buttons.activeSelf}");
                    }
                    break;
                }
            case "vote":
                {
                    // vote 投票する人 投票先 (253 = スキップ)
                    var p = a[1].Split(' ');
                    MeetingHud.Instance.CmdCastVote(byte.Parse(p[0]), byte.Parse(p[1]));
                    sb.AppendLine($"VOTE {p[0]} -> {p[1]}");
                    break;
                }
            // cos 種類 : 本編の着せ替えの ID を TOHL_DATA/cos_種類.txt へ書く (hats/skins/visors/plates/pets)
            case "cos":
                {
                    var kind = a[1].Trim();
                    var hm = HatManager.Instance;
                    System.Collections.Generic.IEnumerable<string> ids = kind switch
                    {
                        "hats" => hm.allHats.Select(x => x.ProdId),
                        "skins" => hm.allSkins.Select(x => x.ProdId),
                        "visors" => hm.allVisors.Select(x => x.ProdId),
                        "plates" => hm.allNamePlates.Select(x => x.ProdId),
                        "pets" => hm.allPets.Select(x => x.ProdId),
                        _ => Array.Empty<string>(),
                    };
                    var list = ids.ToList();
                    System.IO.File.WriteAllLines(System.IO.Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", $"cos_{kind}.txt"), list);
                    sb.AppendLine($"COS {kind} {list.Count}");
                    break;
                }
            // wear 色 帽子 スキン バイザー ペット プレート : 自分の外見を変える (- は変えない)
            case "wear":
                {
                    var p = a[1].Trim().Split(' ');
                    var me = PlayerControl.LocalPlayer;
                    string At(int i) => i < p.Length && p[i] != "-" ? p[i] : null;
                    if (At(0) is string c) me.RpcSetColor(byte.Parse(c));
                    if (At(1) is string h) me.RpcSetHat(h);
                    if (At(2) is string s) me.RpcSetSkin(s);
                    if (At(3) is string v) me.RpcSetVisor(v);
                    if (At(4) is string pt) me.RpcSetPet(pt);
                    if (At(5) is string np) me.RpcSetNamePlate(np);
                    sb.AppendLine("WEAR " + me.Data.DefaultOutfit.GetString());
                    break;
                }
            // silshot 保存先 [大きさ] : 自分の姿 (着せ替えとペットも) だけを背景の透明な PNG に撮る。名前は消して撮る
            case "silshot":
                {
                    var p = a[1].Trim().Split(' ');
                    float size = p.Length > 1 ? float.Parse(p[1]) : 1.1f;
                    float offX = p.Length > 2 ? float.Parse(p[2]) : -0.15f;
                    float offY = p.Length > 3 ? float.Parse(p[3]) : 0.15f;
                    var me = PlayerControl.LocalPlayer;
                    var hidden = new System.Collections.Generic.List<GameObject>();
                    foreach (var t in me.GetComponentsInChildren<TMPro.TextMeshPro>(true))
                        if (t.gameObject.activeSelf) { t.gameObject.SetActive(false); hidden.Add(t.gameObject); }
                    var go = new GameObject("SilCam");
                    var cam = go.AddComponent<Camera>();
                    cam.orthographic = true;
                    cam.orthographicSize = size;
                    cam.transform.position = me.transform.position + new Vector3(offX, offY, -50f);
                    // 床の影は撮らない
                    var shadows = new System.Collections.Generic.List<SpriteRenderer>();
                    foreach (var sr in me.GetComponentsInChildren<SpriteRenderer>(true))
                    {
                        var spriteName = sr.sprite ? sr.sprite.name : "";
                        if (p.Length > 4 && p[4] == "list") sb.AppendLine($"SR {sr.name} sprite={spriteName} on={sr.enabled}");
                        var hideNames = p.Length > 5 ? p[5].Split(',') : Array.Empty<string>();
                        if (sr.enabled && (sr.name.Contains("Shadow", StringComparison.OrdinalIgnoreCase) || spriteName.Contains("Shadow", StringComparison.OrdinalIgnoreCase) || hideNames.Contains(sr.name))) { sr.enabled = false; shadows.Add(sr); }
                    }
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                    cam.cullingMask = 1 << me.gameObject.layer;
                    var rt = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(1024, 1024, TextureFormat.ARGB32, false);
                    tex.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    cam.targetTexture = null;
                    foreach (var h in hidden) h.SetActive(true);
                    foreach (var sr in shadows) sr.enabled = true;
                    byte[] png = ImageConversion.EncodeToPNG(tex);
                    System.IO.File.WriteAllBytes(p[0], png);
                    UnityEngine.Object.Destroy(go);
                    UnityEngine.Object.Destroy(rt);
                    UnityEngine.Object.Destroy(tex);
                    sb.AppendLine($"SILSHOT {p[0]} layer={me.gameObject.layer}");
                    break;
                }
            // plates : 会議の欄のプレートの絵と、その人の今のプレート
            case "numimp":
                {
                    sb.AppendLine($"NUMIMP current={GameOptionsManager.Instance.CurrentGameOptions.NumImpostors} normal={Main.NormalOptions.NumImpostors} vanilla={TownOfHostL.Roles.RoleAssignManager.VanillaImpostorCount()} started={AmongUsClient.Instance.IsGameStarted}");
                    foreach (var p in Main.AllPlayerControls) sb.AppendLine($"  {p.PlayerId} {p.GetCustomRole()} imp={p.Is(CustomRoleTypes.Impostor)}");
                    break;
                }
            case "plates":
                if (MeetingHud.Instance)
                    foreach (var pva in MeetingHud.Instance.playerStates)
                        sb.AppendLine($"PLATE {pva.PlayerId} bg={(pva.Background && pva.Background.sprite ? pva.Background.sprite.name : "-")} data={Utils.GetPlayerById(pva.PlayerId)?.Data?.DefaultOutfit?.NamePlateId}");
                break;
            // petas ID : その人がペットを撫でたのと同じ入口を通す (試し用)
            case "petas":
                PetAbility.Pressed(Utils.GetPlayerById(byte.Parse(a[1].Trim())));
                sb.AppendLine("PETAS " + a[1].Trim());
                break;
            // optname 前 : 名前が「前」で始まる設定の値と鍵
            case "optname":
                foreach (var o in OptionItem.AllOptions.Where(o => o.Name.StartsWith(a[1].Trim())))
                    sb.AppendLine($"{o.Key} = {o.CurrentValue} (default {o.DefaultValue})");
                break;
            // stolen ID : その人に盗人の「次の能力が不発」の印を付ける (試し用)
            case "stolen":
                TownOfHostL.Roles.Impostor.Thief.StolenAbility.Add(Utils.GetPlayerById(byte.Parse(a[1].Trim())), true);
                sb.AppendLine("STOLEN " + a[1].Trim());
                break;
            case "kcdcalc":
                sb.AppendLine($"KCDCALC role={(PlayerControl.LocalPlayer.GetRoleClass() as TownOfHostL.Roles.Core.Interfaces.IKiller)?.CalculateKillCooldown()} default={Options.DefaultKillCooldown} last={TownOfHostL.Roles.AddOns.Impostor.LastImpostor.currentId}");
                PlayerControl.LocalPlayer.ResetKillCooldown();
                sb.AppendLine($"KCD after reset={Main.AllPlayerKillCooldown[PlayerControl.LocalPlayer.PlayerId]}");
                break;
            // speed ID : その人の今の速さ (PlayerSpeed)
            case "speed":
                sb.AppendLine("SPEED " + PlayerSpeed.Get(byte.Parse(a[1].Trim())));
                break;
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
            // die id : その人をその場で死なせる (霊界のチャットを試す)
            case "die":
                {
                    var t = Utils.GetPlayerById(byte.Parse(a[1]));
                    PlayerState.GetByPlayerId(t.PlayerId)?.SetDead(CustomDeathReason.Suicide);
                    t.RpcExileV2();
                    Utils.MarkEveryoneDirtySettings();
                    sb.AppendLine($"DIE {t.Data.PlayerName} dead={t.Data.IsDead}");
                    break;
                }
            // updatenotice 1.0.9 : 新しい版が出たことにして、チャットの知らせを出す
            case "updatenotice":
                UpdateNotice.DebugPretend(a[1].Trim());
                sb.AppendLine($"UPDATENOTICE has={ModUpdater.hasUpdate} latest={ModUpdater.latestVersion}");
                break;
            // optinfo 設定の名前 : 親と値と、画面に出ているか
            case "optinfo":
                foreach (var o in OptionItem.AllOptions.Where(o => o.Name == a[1].Trim()))
                    sb.AppendLine($"OPTINFO {o.Name} parent={o.Parent?.Name} value={o.GetBool()} parentOn={o.Parent?.GetBool()} tab={o.Tab}");
                break;
            // opt 設定の名前 値 : 同じ名前の設定を全部その値にする (例: opt GuesserGuessMethod 1)
            case "opt":
                {
                    var p = a[1].Split(' ');
                    int n = 0;
                    foreach (var o in OptionItem.AllOptions.Where(o => o.Name == p[0])) { o.SetValue(int.Parse(p[1]), false); n++; }
                    sb.AppendLine($"OPT {p[0]} = {p[1]} ({n})");
                    break;
                }
            // autopreset make|rebalance|undo|style N|backup|restore|state : おまかせ・バックアップを試す (手元だけ)
            case "autopreset":
                {
                    var p = a[1].Trim().Split(' ');
                    // 手元の部屋はロビーでも Started なので、試す間だけ Joined にする
                    var keepState = AmongUsClient.Instance.GameState;
                    if (!GameStates.IsInGame) AmongUsClient.Instance.GameState = AmongUsClient.GameStates.Joined;
                    try {
                    switch (p[0])
                    {
                        case "make": sb.AppendLine(TownOfHostL.Modules.AutoPreset.Generate()); break;
                        case "reroll": sb.AppendLine(TownOfHostL.Modules.AutoPreset.Generate(true)); break;
                        case "rebalance": sb.AppendLine(TownOfHostL.Modules.AutoPreset.Rebalance()); break;
                        case "undo": sb.AppendLine(TownOfHostL.Modules.AutoPreset.Undo()); break;
                        case "style": TownOfHostL.Modules.AutoPreset.CurrentStyle = (TownOfHostL.Modules.AutoPreset.Style)int.Parse(p[1]); sb.AppendLine("STYLE " + TownOfHostL.Modules.AutoPreset.CurrentStyle); break;
                        case "rerollflag": TownOfHostL.Modules.AutoPreset.RerollEachGame = p[1] == "1"; sb.AppendLine("REROLL " + TownOfHostL.Modules.AutoPreset.RerollEachGame); break;
                        case "backup": sb.AppendLine(TownOfHostL.Modules.PresetBackup.Make("manual")); break;
                        case "restore": { var f = TownOfHostL.Modules.PresetBackup.LatestForRestore(); sb.AppendLine($"RESTORE {f} -> {TownOfHostL.Modules.PresetBackup.Restore(f)}"); break; }
                        case "save": sb.AppendLine(TownOfHostL.SettingsUI.PresetStore.Save(p[1])); break;
                        case "delete": sb.AppendLine(TownOfHostL.SettingsUI.PresetStore.Delete(p[1])); break;
                        case "state":
                            {
                                var on = Options.CustomRoleSpawnChances.Where(kv => kv.Value.GetInt() > 0).Select(kv => $"{kv.Key}:{kv.Value.GetInt()}%/{(Options.CustomRoleCounts.TryGetValue(kv.Key, out var c) ? c.GetInt() : -1)}");
                                sb.AppendLine("ON " + string.Join(" ", on));
                                sb.AppendLine($"PCC {TownOfHostL.Roles.PlayerCountComposition.Enabled.GetBool()} host={AmongUsClient.Instance.AmHost} state={AmongUsClient.Instance.GameState} ingame={GameStates.IsInGame}");
                                foreach (var n in new[] { 4, 7, 10, 15 })
                                    sb.AppendLine($"N{n} " + string.Join(" ", new[] { TownOfHostL.Roles.Core.CustomRoleTypes.Impostor, TownOfHostL.Roles.Core.CustomRoleTypes.Madmate, TownOfHostL.Roles.Core.CustomRoleTypes.Neutral, TownOfHostL.Roles.Core.CustomRoleTypes.Crewmate }.Select(t => $"{t}={TownOfHostL.Roles.PlayerCountComposition.Get(n, t)}")));
                                sb.AppendLine("BACKUPS " + string.Join(" ", TownOfHostL.Modules.PresetBackup.List().Select(System.IO.Path.GetFileName)));
                                break;
                            }
                    }
                    } finally { AmongUsClient.Instance.GameState = keepState; }
                    break;
                }
            case "pet":
                // フリープレイは本編の状態がロビー (Joined) のままで入口が通らないので、役職へ直接渡す
                if (GameStates.IsFreePlay) (PlayerControl.LocalPlayer.GetRoleClass() as TownOfHostL.Roles.Core.Interfaces.IUsePetButton)?.OnPet();
                else PetAbility.Pressed(PlayerControl.LocalPlayer);
                sb.AppendLine($"PET self={PlayerControl.LocalPlayer.Data?.Role?.Role} kill={HudManager.Instance.KillButton.isActiveAndEnabled} prog={PlayerControl.LocalPlayer.GetRoleClass()?.GetProgressText()}");
                break;
            case "nativedump":
                sb.AppendLine(NativeDump.Run(a[1].Trim()));
                break;
            case "roleto":
                sb.AppendLine(TownOfHostL.Modules.Net.ChatShield.DebugRoleTo(ushort.Parse(a[1].Trim())));
                break;
            case "myrole":
                {
                    var t = Utils.GetPlayerById(byte.Parse(a[1].Trim()));
                    var r = t.Data.Role;
                    sb.AppendLine($"ROLE type={t.Data.RoleType} obj={(r ? r.Role.ToString() : "null")}");
                    break;
                }
            case "shieldtest":
                sb.AppendLine(TownOfHostL.Modules.Net.ChatShield.DebugSelfTest(a.Length > 1 && a[1].Contains("hold"), a.Length > 1 && a[1].Contains("norole")));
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
            // othertext 見る人 見られる人 : 役職によらない名前の下・印 (LowerOthers・MarkOthers) を、その組で作って見せる
            case "othertext":
                {
                    var p = a[1].Split(' ');
                    var seer = Utils.GetPlayerById(byte.Parse(p[0]));
                    var seen = Utils.GetPlayerById(byte.Parse(p[1]));
                    sb.AppendLine("LOWER " + CustomRoleManager.GetLowerTextOthers(seer, seen));
                    sb.AppendLine("MARK " + CustomRoleManager.GetMarkOthers(seer, seen));
                    sb.AppendLine("SELF " + (seen.GetRoleClass()?.GetLowerText(seer, seen) ?? ""));
                    break;
                }
            case "nametext":
                {
                    // nametext <文> = 自分の名前の欄にそのまま入れる (\n は改行)。名前の位置も返す
                    var nt = PlayerControl.LocalPlayer.cosmetics.nameText;
                    nt.text = (a.Length > 1 ? a[1] : "").Replace("\\n", "\n");
                    nt.ForceMeshUpdate();
                    var cam = Camera.main;
                    var b0 = nt.textBounds;
                    sb.AppendLine($"NAMETEXT align={nt.alignment} base0={nt.textInfo.lineInfo[0].baseline:0.000} bounds={b0.center}/{b0.size}");
                    break;
                }
            case "mistle":
                TownOfHostL.Roles.AddOns.Common.Mistletoe.Preview(a.Length > 1 ? a[1].Trim() : "off");
                sb.AppendLine("MISTLE");
                break;
            // replayintro : 本物のイントロ (本編の IntroCutscene) を今の役職でもう一度流す
            case "replayintro":
                HudManager.Instance.StartCoroutine(HudManager.Instance.CoShowIntro());
                sb.AppendLine("REPLAYINTRO");
                break;
            case "introfx":
                {
                    // introfx = 最初から流す / introfx 0.4 = その時間で止める / introfx off
                    var v = a.Length > 1 ? a[1].Trim() : "";
                    if (v == "off") TownOfHostL.Modules.IntroFx.Stop();
                    else TownOfHostL.Modules.IntroFx.Preview(v == "" ? -1f : float.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
                    sb.AppendLine("INTROFX " + v);
                    break;
                }
            case "samframe":
                {
                    // samframe 1 left = 1 コマ目を止めて出す / samframe off
                    var f = typeof(TownOfHostL.Roles.Impostor.Samurai).GetField("slashing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    var dict = (System.Collections.Generic.Dictionary<byte, (int frame, bool left)>)f.GetValue(null);
                    var v = (a.Length > 1 ? a[1] : "off").Trim().Split(' ');
                    if (v[0] == "off") dict[PlayerControl.LocalPlayer.PlayerId] = (-1, false);
                    else dict[PlayerControl.LocalPlayer.PlayerId] = (int.Parse(v[0]), v.Length > 1 && v[1] == "left");
                    Utils.NotifyRoles();
                    sb.AppendLine("SAMFRAME " + string.Join(" ", v));
                    break;
                }
            case "samfx":
                {
                    var sam = PlayerControl.LocalPlayer.GetRoleClass() as TownOfHostL.Roles.Impostor.Samurai;
                    if (sam == null) { sb.AppendLine("NOTSAMURAI"); break; }
                    sam.PlaySlash(a.Length > 1 && a[1].Trim() == "left");
                    sb.AppendLine("SAMFX");
                    break;
                }
            // newyear 秒 : 年越しの何秒前にするか (newyear off で戻す)
            case "newyear":
                {
                    var v = a.Length > 1 ? a[1].Trim() : "off";
                    if (v == "off") TownOfHostL.Modules.NewYearCountdown.DebugShift = TimeSpan.Zero;
                    else
                    {
                        var now = DateTime.Now;
                        TownOfHostL.Modules.NewYearCountdown.DebugShift = new DateTime(now.Year + 1, 1, 1) - now - TimeSpan.FromSeconds(double.Parse(v));
                    }
                    sb.AppendLine("NEWYEAR " + TownOfHostL.Modules.NewYearCountdown.DebugShift);
                    break;
                }
            case "sysstyle":
                TownOfHostL.Patches.SystemChatStylePatch.Off = a.Length > 1 && a[1].Trim() == "off";
                sb.AppendLine("SYSSTYLE off=" + TownOfHostL.Patches.SystemChatStylePatch.Off);
                break;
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
            case "webexport":
                sb.AppendLine("WEBEXPORT " + TownOfHostL.Modules.WebExport.Run(a[1].Trim()));
                break;
            case "vset":
                // 本編の設定 (FloatOptionNames) を変える: vset KillCooldown 25
                {
                    var v = string.Join(" ", a.Skip(1)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    GameOptionsManager.Instance.CurrentGameOptions.SetFloat(Enum.Parse<AmongUs.GameOptions.FloatOptionNames>(v[0], true), float.Parse(v[1]));
                    sb.AppendLine("VSET " + v[0] + " " + v[1]);
                    break;
                }
            // 毎フレームの重さ: perf start で測り始め、perf stop で結果を出す (Modules/PerfProbe)
            case "perf":
                if (a.Length > 1 && a[1].Trim() == "stop") sb.Append(PerfProbe.Stop());
                else { PerfProbe.Start(); sb.AppendLine("PERF START"); }
                break;
            default:
                sb.AppendLine("UNKNOWN");
                break;
        }
    }
}
#endif
