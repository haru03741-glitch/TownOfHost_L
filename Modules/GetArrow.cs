using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TownOfHostL
{
    public static class GetArrow
    {
        class ArrowInfo
        {
            public byte From;
            public Vector3 To;
            public ArrowInfo(byte from, Vector3 to)
            {
                From = from;
                To = to;
            }
            public bool Equals(ArrowInfo obj)
            {
                return From == obj.From && To == obj.To;
            }
            public override string ToString()
            {
                return $"(From:{From} To:{To})";
            }
        }
        static Dictionary<ArrowInfo, string> TargetArrows = new();
        static readonly Dictionary<byte, float> LastUpdateTime = new();
        static readonly string[] Arrows = {
            "↑",
            "↗",
            "→",
            "↘",
            "↓",
            "↙",
            "←",
            "↖",
            "・"
        };
        [Attributes.GameModuleInitializer]
        public static void Init()
        {
            TargetArrows.Clear();
            LastUpdateTime.Clear();
        }
        /// <summary>
        /// 新たにターゲット矢印対象を登録
        /// </summary>
        /// <param name="seer"></param>
        /// <param name="position"></param>
        /// <param name="coloredArrow"></param>
        public static void Add(byte seer, Vector3 position)
        {
            var arrowInfo = new ArrowInfo(seer, position);
            if (!TargetArrows.Any(a => a.Key.Equals(arrowInfo)))
                TargetArrows[arrowInfo] = "・";
        }
        /// <summary>
        /// ターゲットの削除
        /// </summary>
        /// <param name="seer"></param>
        /// <param name="position"></param>
        public static void Remove(byte seer, Vector3 position)
        {
            var arrowInfo = new ArrowInfo(seer, position);
            var removeList = new List<ArrowInfo>(TargetArrows.Keys.Where(k => k.Equals(arrowInfo)));
            foreach (var arrow in removeList)
            {
                TargetArrows.Remove(arrow);
            }
        }
        /// <summary>
        /// タイプの同じターゲットの全削除
        /// </summary>
        /// <param name="seer"></param>
        public static void RemoveAllTarget(byte seer)
        {
            var removeList = new List<ArrowInfo>(TargetArrows.Keys.Where(k => k.From == seer));
            foreach (var arrowInfo in removeList)
            {
                TargetArrows.Remove(arrowInfo);
            }
        }
        /// <summary>
        /// 見ることのできるすべてのターゲット矢印を取得
        /// </summary>
        /// <param name="seer"></param>
        /// <returns></returns>
        public static string GetArrows(PlayerControl seer, params Vector3[] position)
        {
            var arrows = "";
            foreach (var arrowInfo in TargetArrows.Keys.Where(ai => ai.From == seer.PlayerId && position.Contains(ai.To)))
            {
                arrows += TargetArrows[arrowInfo];
            }
            return arrows;
        }
        /// <summary>
        /// FixedUpdate毎にターゲット矢印を確認
        /// 更新があったらNotifyRolesを発行
        /// </summary>
        /// <param name="seer"></param>
        public static void OnFixedUpdate(PlayerControl seer)
        {
            if (!GameStates.IsInTask) return;
            // 全員の FixedUpdate から呼ばれるので、矢印が無い間は何も作らない
            if (TargetArrows.Count == 0) return;
            // ターゲット矢印の更新間隔。
            // 従来は「通常0.1秒 / 超軽量化ON時のみ0.2秒」だったが、矢印の追従間隔としては
            // 0.2秒でも体感の差はほぼ無く、常時この間隔にすることで軽量化モードを
            // 意識させずに常に負荷を抑えられるようにした(超軽量化ON時はさらに0.3秒に)。
            float updateInterval = 0.2f;
            if (true
                && LastUpdateTime.TryGetValue(seer.PlayerId, out var lastUpdate)
                && Time.time - lastUpdate < updateInterval) return;
            LastUpdateTime[seer.PlayerId] = Time.time;
            var seerId = seer.PlayerId;
            var seerIsDead = !seer.IsAlive();
            // 軽量化: LINQ(Where + List変換)は呼び出しのたびにイテレータ/クロージャの
            // アロケーションが発生するため、素直なforeachに置き換えて確保を減らす。
            var arrowList = new List<ArrowInfo>();
            foreach (var key in TargetArrows.Keys)
            {
                if (key.From == seerId) arrowList.Add(key);
            }
            if (arrowList.Count == 0) return;
            var update = false;
            foreach (var arrowInfo in arrowList)
            {
                var position = arrowInfo.To;
                position.z = 0;
                var seerpos = seer.transform.position;
                seerpos.z = 0;
                var dir = position - seerpos;
                int index;
                if (dir.magnitude < 2)
                {
                    index = 8;
                }
                else
                {
                    //-22.5～22.5度を0とするindexに変換
                    // 下が0度、左側が+180まで右側が-180まで
                    // 180度足すことで上が0度の時計回り
                    // 45度単位のindexにするため45/2を加算
                    var angle = Vector3.SignedAngle(Vector3.down, dir, Vector3.back) + 180 + 22.5;
                    index = ((int)(angle / 45)) % 8;
                }
                var arrow = Arrows[index];
                if (TargetArrows[arrowInfo] != arrow)
                {
                    TargetArrows[arrowInfo] = arrow;
                    update = true;
                }
            }
            if (update)
            {
                Utils.NotifyRoles(SpecifySeer: seer);
            }
        }
    }
}
