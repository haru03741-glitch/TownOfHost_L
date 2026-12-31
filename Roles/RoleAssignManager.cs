using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

using TownOfHostL.Core.Modes;

namespace TownOfHostL.Roles
{
    public static class RoleAssignManager
    {
        class RandomAssignOptions
        {
            public int Min => min();
            private Func<int> min;
            public int Max => max();
            private Func<int> max;

            private RandomAssignOptions(OptionItem parent, CustomRoleTypes roleTypes, int maxCount)
            {
                var replacementDictionary = new Dictionary<string, string>()
                { { "%roleType%", GetString( $"CustomRoleTypes.{roleTypes}") } };

                var minOption = IntegerOptionItem.Create("RoleTypeMin", new(0, maxCount, 1), 0, TabGroup.ModMainSettings, false)
                    .SetParent(parent)
                    .SetKeyName($"RoleTypeMin.{roleTypes}")
                    .SetValueFormat(OptionFormat.Players);
                var maxOption = IntegerOptionItem.Create("RoleTypeMax", new(0, maxCount, 1), 0, TabGroup.ModMainSettings, false)
                    .SetParent(parent)
                    .SetKeyName($"RoleTypeMax.{roleTypes}")
                    .SetValueFormat(OptionFormat.Players);

                minOption.ReplacementDictionary =
                maxOption.ReplacementDictionary = replacementDictionary;

                min = () => minOption.GetInt();
                max = () => maxOption.GetInt();

                RandomAssignOptionsCollection.Add(roleTypes, this);
            }
            public static RandomAssignOptions Create(OptionItem parent, CustomRoleTypes roleTypes, int maxCount = 15)
                => new(parent, roleTypes, maxCount);
        }
        private static AssignAlgorithm AssignMode => assignMode();
        private static Func<AssignAlgorithm> assignMode;
        private enum AssignAlgorithm
        {
            Fixed,
            Random
        }
        private static readonly string[] AssignModeSelections =
        {
            "AssignAlgorithm.Fixed",
            "AssignAlgorithm.Random"
        };
        private static CustomRoles[] AllMainRoles => CustomRolesHelper.AllMainRoles;
        public static OptionItem OptionAssignMode;
        private static Dictionary<CustomRoleTypes, RandomAssignOptions> RandomAssignOptionsCollection = new(CustomRolesHelper.AllRoleTypes.Length);
        private static Dictionary<CustomRoleTypes, int> AssignCount = new(CustomRolesHelper.AllRoleTypes.Length);
        private static List<CustomRoles> AssignRoleList = new(CustomRolesHelper.AllRoles.Length);
        private static List<CustomRoles> LaterAddOnList = new();
        public static void SetupOptionItem()
        {
            OptionAssignMode = StringOptionItem.Create("AssignMode", AssignModeSelections, 0, TabGroup.ModMainSettings, false)
                .SetColor(Palette.LightBlue);

            assignMode = () => (AssignAlgorithm)OptionAssignMode.GetInt();
            RandomAssignOptionsCollection.Clear();
            RandomAssignOptions.Create(OptionAssignMode, CustomRoleTypes.Impostor, 3);
            RandomAssignOptions.Create(OptionAssignMode, CustomRoleTypes.Madmate);
            RandomAssignOptions.Create(OptionAssignMode, CustomRoleTypes.Crewmate);
            RandomAssignOptions.Create(OptionAssignMode, CustomRoleTypes.Neutral);
            PlayerCountComposition.SetupOptionItem();
            PlayerCountTasks.SetupOptionItem();
            SetupComboOptions();
            Modules.RoleDraft.SetupCustomOption();
            Modules.Craft.SetupCustomOption();
        }
        public static bool CheckRoleCount()
        {
            var playerCount = PlayerCountComposition.CountedPlayers;
            Func<CustomRoleTypes, (int min, int max)> range;
            if (PlayerCountComposition.IsOn) { var counted = PlayerCountComposition.CountedPlayers; range = t => PlayerCountComposition.Get(counted, t); }
            else if (AssignMode == AssignAlgorithm.Fixed)
            {
                int setCount = GetCandidateRoleList(1).Sum(r => r.GetAssignUnitRolesArray().Length);
                if (setCount > playerCount) WarnOverPlayers(setCount, playerCount);
                return true;
            }
            else range = RandomRange;
            var result = true;

            var (min, max) = range(CustomRoleTypes.Impostor);
            if (min > max || min >= playerCount)
            {
                var msg = GetString("Warning.NotMatchImpostorCount");
                Logger.SendInGame(msg);
                Logger.Warn(msg, "BeginGame");
                result = false;
            }
            var roleMinCount = 0;
            foreach (var type in RandomAssignOptionsCollection.Keys)
                roleMinCount += range(type).min;
            if (roleMinCount > playerCount)
            {
                var msg = GetString("Warning.NotMatchRoleCount");
                Logger.SendInGame(msg);
                Logger.Warn(msg, "BeginGame");
                result = false;
            }
            else
            {
                int maxSum = 0;
                foreach (var type in RandomAssignOptionsCollection.Keys)
                    if (type != CustomRoleTypes.Crewmate) maxSum += range(type).max;
                if (maxSum > playerCount) WarnOverPlayers(maxSum, playerCount);
            }

            return result;
        }
        public static int? KnownImpostorCount(int players)
        {
            (int min, int max) r;
            if (PlayerCountComposition.IsOn) r = PlayerCountComposition.Get(players, CustomRoleTypes.Impostor);
            else if (AssignMode == AssignAlgorithm.Random && RandomAssignOptionsCollection.TryGetValue(CustomRoleTypes.Impostor, out var o)) r = (o.Min, o.Max);
            else return Main.NormalOptions?.NumImpostors;
            if (Math.Max(r.min, r.max) != r.min) return null;
            return Math.Clamp(r.min, 0, Math.Max(0, players - 1));
        }
        public static int VanillaImpostorCount()
        {
            var players = Main.AllPlayerControls.Where(p => !TownOfHostL.Core.CustomNetObject.Is(p)).ToArray();
            int actual = players.Count(p => p.Is(CustomRoleTypes.Impostor));
            if (KnownImpostorCount(players.Length) is int) return Math.Max(1, actual);
            (int min, int max) r = PlayerCountComposition.IsOn ? PlayerCountComposition.Get(players.Length, CustomRoleTypes.Impostor) : RandomRange(CustomRoleTypes.Impostor);
            return Math.Max(1, Math.Max(actual, Math.Clamp(r.max, 0, Math.Max(0, players.Length - 1))));
        }
        static void WarnOverPlayers(int setCount, int playerCount)
        {
            var msg = string.Format(GetString("Warning.RoleCountOverPlayers"), setCount, playerCount);
            Logger.SendInGame(msg);
            Logger.Warn(msg, "BeginGame");
        }
        private static (int min, int max) RandomRange(CustomRoleTypes type)
        {
            var o = RandomAssignOptionsCollection[type];
            if (type == CustomRoleTypes.Impostor && o.Max <= 0)
            {
                int n = Main.NormalOptions?.NumImpostors ?? 1;
                return (n, n);
            }
            return (o.Min, o.Max);
        }
        public static int? ImpostorCountOverride;
        public static void SelectAssignRoles()
        {
            AssignCount.Clear();
            AssignRoleList.Clear();
            LaterAddOnList.Clear();

            ImpostorCountOverride = null;
            PlayerCountComposition.FollowPlayerCount();
            if (PlayerCountComposition.IsOn)
            {
                var players = PlayerCountComposition.CountedPlayers;
                Logger.Info($"人数ごとの構成を使う ({players} 人)", "AssignCount");
                SetRandomAssignCount(t => PlayerCountComposition.Get(players, t));
                SetRandomAssignRoleList();
                SetAddOnsList(false);
            }
            else switch (AssignMode)
            {
                case AssignAlgorithm.Fixed:
                    SetFixedAssignRole();
                    SetAddOnsList(true);
                    break;
                case AssignAlgorithm.Random:
                    SetRandomAssignCount(RandomRange);
                    SetRandomAssignRoleList();
                    SetAddOnsList(false);
                    break;
            }

            ApplyComboRules();
            AssignRoleList.RemoveAll(Modules.RoleDraft.IsBanned);
            if (AssignRoleList.Contains(CustomRoles.LoversBreaker) && Roles.Neutral.LoversBreaker.ShouldRemoveFromAssignment(AssignRoleList.Concat(LaterAddOnList)))
                AssignRoleList.RemoveAll(role => role == CustomRoles.LoversBreaker);
            if (!PlayerCountComposition.IsOn && AssignMode == AssignAlgorithm.Fixed)
                foreach (var roleType in CustomRolesHelper.AllRoleTypes)
                    AssignCount[roleType] = AssignRoleList.Count(role => !role.IsAttribute() && role.GetAssignRoleType() == roleType);
            SuddenDeath.AdjustAssignList(AssignRoleList);
            if (SnowMountain.Active)
            {
                AssignRoleList.Clear();
                LaterAddOnList.Clear();
            }
            AssignRoleList.Sort();
            Logger.Info($"{string.Join(", ", AssignCount)}", "AssignCount");
            Logger.Info($"{string.Join(", ", AssignRoleList)}", "AssignRoleList");
            if (LaterAddOnList.Count > 0) Logger.Info($"{string.Join(", ", LaterAddOnList)}", "LaterAddOnList");
        }
        private static void SetFixedAssignRole()
        {
            int numImpostorsLeft = Math.Min(PlayerCountComposition.CountedPlayers, Main.RealOptionsData.GetInt(Int32OptionNames.NumImpostors));
            int numOthersLeft = PlayerCountComposition.CountedPlayers - numImpostorsLeft;
            var rand = IRandom.Instance;

            foreach (var role in GetCandidateRoleList(0).OrderBy(x => Guid.NewGuid()))
            {
                if (numImpostorsLeft <= 0 && numOthersLeft <= 0) break;

               
                var chance = role.GetChance();
                if (chance < 100)
                {
                    var r = rand.Next(100);
                    if (r >= chance) continue;
                }

                var targetRoles = role.GetAssignUnitRolesArray();
                var numImpostorAssign = targetRoles.Count(role => role.GetAssignRoleType() == CustomRoleTypes.Impostor);
                var numOthersAssign = targetRoles.Length - numImpostorAssign;
                if ((numImpostorAssign > numImpostorsLeft
                || numOthersAssign > numOthersLeft) && !SuddenDeath.Active) continue;

                AssignRoleList.AddRange(targetRoles);
                numImpostorsLeft -= numImpostorAssign;
                numOthersLeft -= numOthersAssign;
            }

            foreach (var roleType in CustomRolesHelper.AllRoleTypes)
            {
                var count = AssignRoleList.Count(role => role.GetAssignRoleType() == roleType);
                AssignCount.Add(roleType, count);
            }
        }
        private static void SetRandomAssignCount(Func<CustomRoleTypes, (int min, int max)> range)
        {
            var rand = IRandom.Instance;
            var playerCount = PlayerCountComposition.CountedPlayers;
            var (impMin, impMax) = range(CustomRoleTypes.Impostor);
            int numImpostors = Math.Clamp(rand.Next(impMin, Math.Max(impMin, impMax) + 1), 0, Math.Max(0, playerCount - 1));
            int numOthers = playerCount - numImpostors;
            var otherTypes = RandomAssignOptionsCollection.Keys.Where(x => x != CustomRoleTypes.Impostor).ToList();

            List<CustomRoleTypes> otherRoleTypesList = new();
            if (numOthers > 0)
            {
                foreach (var roleType in otherTypes)
                    otherRoleTypesList.AddRange(Enumerable.Repeat(roleType, range(roleType).min).ToList());

                while (otherRoleTypesList.Count > numOthers)
                    otherRoleTypesList.RemoveAt(rand.Next(otherRoleTypesList.Count));

                int numAdditional = numOthers - otherRoleTypesList.Count;
                if (numAdditional > 0)
                {
                    List<CustomRoleTypes> additionalList = new();
                    foreach (var roleType in otherTypes)
                    {
                        var (min, max) = range(roleType);
                        int additionalCount = rand.Next(Math.Max(0, max - min) + 1);

                        additionalList.AddRange(Enumerable.Repeat(roleType, additionalCount).ToList());
                    }

                    while (additionalList.Count > numAdditional)
                        additionalList.RemoveAt(rand.Next(additionalList.Count));

                    otherRoleTypesList.AddRange(additionalList);
                }
            }

            foreach (var roleTypes in RandomAssignOptionsCollection.Keys)
            {
                if (roleTypes == CustomRoleTypes.Impostor) AssignCount.Add(roleTypes, numImpostors);
                else AssignCount.Add(roleTypes, otherRoleTypesList.Count(x => x == roleTypes));
            }
            ImpostorCountOverride = numImpostors;
        }
        private static void SetRandomAssignRoleList()
        {
            List<(CustomRoles, int)> randomRoleTicketPool = new();
            var rand = IRandom.Instance;
            var assignCount = new Dictionary<CustomRoleTypes, int>(AssignCount);
            foreach (var role in GetCandidateRoleList(100).OrderBy(x => Guid.NewGuid()))
            {
                var targetRoles = role.GetAssignUnitRolesArray();
                if (CustomRolesHelper.AllRoleTypes.Any(
                    type => assignCount.TryGetValue(type, out var count) &&
                    targetRoles.Count(role => role.GetAssignRoleType() == type) > count
                )) continue;

                foreach (var targetRole in targetRoles)
                {
                    AssignRoleList.Add(targetRole);
                    var targetRoleType = targetRole.GetAssignRoleType();
                    if (assignCount.ContainsKey(targetRoleType))
                        assignCount[targetRoleType]--;
                }
            }
            if (assignCount.All(kvp => kvp.Value <= 0)) return;

            foreach (var role in AllMainRoles.OrderBy(x => Guid.NewGuid()))
            {
                if (!role.IsAssignable()) continue;
                if (Options.CustomRoleSpawnChances.TryGetValue(role, out var ticketOption) && !ModeCatalog.Current.ShowsOption(ticketOption)) continue;

                var chance = role.GetChance();
                var count = role.GetAssignCount();
                if (chance is 0 or 100) continue;
                if (count == 0) continue;
                for (var i = 0; i < count; i++)
                {
                    if (chance < 100 && rand.Next(100) >= chance) continue;
                    randomRoleTicketPool.Add((role, i));
                }
            }

            while (assignCount.Any(kvp => kvp.Value > 0) && randomRoleTicketPool.Count > 0)
            {
                var selectedTicket = randomRoleTicketPool[rand.Next(randomRoleTicketPool.Count)];
                Logger.Info($"{selectedTicket.Item1.Key()}", "SetRandomAssignRoleList");
                var targetRoles = selectedTicket.Item1.GetAssignUnitRolesArray();
                Logger.Info($"{targetRoles}", "SetRandomAssignRoleList");
                if (CustomRolesHelper.AllRoleTypes.Where(type => type != CustomRoleTypes.Unit).All(type => targetRoles.Count(role => role.GetAssignRoleType() == type) <= assignCount[type]))
                {
                    foreach (var targetRole in targetRoles)
                    {
                        AssignRoleList.Add(targetRole);
                        assignCount[targetRole.GetAssignRoleType()]--;
                    }
                }
                randomRoleTicketPool.RemoveAll(x => x == selectedTicket);
            }
        }
        private static void SetAddOnsList(bool isFixedAssign = false)
        {
            foreach (var subRole in CustomRolesHelper.AllAddOnRoles)
            {
                var chance = subRole.GetChance();
                var count = subRole.GetAssignCount();
                if (chance == 0 || count == 0 || Modules.RoleDraft.IsBanned(subRole)) continue;
                var target = subRole.IsFirstWriteAddOn() ? LaterAddOnList : AssignRoleList;
                var rnd = IRandom.Instance;
                for (var i = 0; i < count; i++) 
                    if (rnd.Next(100) < chance)
                        target.AddRange(subRole.GetAssignUnitRolesArray());
            }
        }
        private static List<CustomRoles> GetCandidateRoleList(int availableRate)
        {
            var candidateRoleList = new List<CustomRoles>();
            foreach (var role in AllMainRoles)
            {
                if (!role.IsAssignable()) continue;
                if (Options.CustomRoleSpawnChances.TryGetValue(role, out var spawnOption) && !ModeCatalog.Current.ShowsOption(spawnOption)) continue;

                var chance = role.GetChance();
                var count = role.GetAssignCount();
                if (chance < availableRate || count == 0) continue;
                candidateRoleList.AddRange(Enumerable.Repeat(role, count).ToList());
            }
            return candidateRoleList;
        }
        public static RoleAssignInfo GetRoleAssignInfo(this CustomRoles role) =>
            CustomRoleManager.GetRoleInfo(role)?.AssignInfo;
        private static CustomRoleTypes GetAssignRoleType(this CustomRoles role) =>
            Modules.RoleMoves.AssignType(role) ?? role.GetRoleAssignInfo()?.AssignRoleType ?? role.GetCustomRoleTypes();
        private static bool IsAssignable(this CustomRoles role)
            => (role.GetRoleAssignInfo()?.IsInitiallyAssignable ?? true) && !(Modules.RoleDraft.Banned.Count > 0 && role.GetAssignUnitRolesArray().Append(role).Any(Modules.RoleDraft.IsBanned));
        private static int GetAssignCount(this CustomRoles role)
        {
            int maximumCount = role.GetCount();
            if (role.GetRoleAssignInfo()?.AssignWholeCountAsUnit == true) return maximumCount > 0 ? 1 : 0;
            int assignUnitCount = role.GetRoleAssignInfo()?.AssignUnitCount ??
                role switch
                {
                    CustomRoles.Lovers => 2,
                    _ => 1,
                };
            return maximumCount / assignUnitCount;
        }
        internal static CustomRoles[] GetAssignUnitRolesArray(this CustomRoles role)
            => role.GetRoleAssignInfo()?.AssignUnitRolesGetter?.Invoke() ??
            role.GetRoleAssignInfo()?.AssignUnitRoles ??
            role switch
            {
                CustomRoles.Lovers => new CustomRoles[2] { CustomRoles.Lovers, CustomRoles.Lovers },
                _ => new CustomRoles[1] { role },
            };
        private const int ComboSlots = 6;
        private const int ComboPicks = 20;
        public static OptionItem OptionNotTogether, OptionTogether;
        private static readonly List<List<FilterOptionItem>> NotTogetherRules = new();
        private static readonly List<List<FilterOptionItem>> TogetherRules = new();

        private static List<FilterOptionItem> ComboGroup(OptionItem parent, string prefix, int i, string labelA, string labelB, string joiner, string hint)
        {
            var items = new List<FilterOptionItem>
            {
                ComboRole(parent, $"{prefix}{i}A", labelA, i),
                ComboRole(parent, $"{prefix}{i}B", labelB, i),
            };
            for (int k = 3; k <= ComboPicks; k++) items.Add(ComboRole(parent, $"{prefix}{i}_{k}", labelB, i));
            FilterOptionItem.LinkCollapsed(joiner, hint, items.ToArray());
            return items;
        }

        private static FilterOptionItem ComboRole(OptionItem parent, string key, string labelKey, int n)
        {
            var o = new FilterOptionItem("RoleComboRole", 0, TabGroup.ModMainSettings, false, true, true, true, true, false);
            o.SetParent(parent);
            o.SetKeyName(key);
            o.SetOptionName(() => string.Format(GetString(labelKey), n));
            o.SetGameMode(CustomGameMode.Standard);
            return o;
        }

        private const int RoleComboPicks = 8;
        private static readonly Dictionary<CustomRoles, List<FilterOptionItem>> RoleWith = new();
        private static readonly Dictionary<CustomRoles, List<FilterOptionItem>> RoleWithout = new();

        public static void SetupRoleCombo(CustomRoles role, OptionItem parent, TabGroup tab)
        {
            RoleWith[role] = RoleComboGroup(role, parent, tab, "RoleComboWith", "With", "RolePick.HintWith");
            RoleWithout[role] = RoleComboGroup(role, parent, tab, "RoleComboWithout", "Without", "RolePick.HintWithout");
        }

        private static List<FilterOptionItem> RoleComboGroup(CustomRoles role, OptionItem parent, TabGroup tab, string name, string key, string hint)
        {
            var items = new List<FilterOptionItem>();
            for (int k = 1; k <= RoleComboPicks; k++)
            {
                var o = new FilterOptionItem(name, 0, tab, false, true, true, true, true, false, () => new[] { role });
                o.SetParent(parent);
                o.SetKeyName($"{key}{k}");
                o.SetGameMode(CustomGameMode.Standard);
                items.Add(o);
            }
            FilterOptionItem.LinkCollapsed(", ", hint, items.ToArray());
            return items;
        }

        private static IEnumerable<(CustomRoles a, CustomRoles b)> RoleRules(Dictionary<CustomRoles, List<FilterOptionItem>> rules)
        {
            if (Options.CurrentGameMode != CustomGameMode.Standard) yield break;
            foreach (var (role, items) in rules)
                foreach (var o in items)
                {
                    var r = o.GetRole();
                    if (r != CustomRoles.NotAssigned && r != role) yield return (role, r);
                }
        }

        private static void SetupComboOptions()
        {
            NotTogetherRules.Clear();
            TogetherRules.Clear();
            OptionNotTogether = BooleanOptionItem.Create("RoleComboNotTogether", false, TabGroup.ModMainSettings, false)
                .SetColor(Palette.LightBlue).SetGameMode(CustomGameMode.Standard);
            for (int i = 1; i <= ComboSlots; i++)
                NotTogetherRules.Add(ComboGroup(OptionNotTogether, "NotTogether", i, "RoleCombo.NotA", "RoleCombo.NotB", " × ", "RoleCombo.HintNot"));
            OptionTogether = BooleanOptionItem.Create("RoleComboTogether", false, TabGroup.ModMainSettings, false)
                .SetColor(Palette.LightBlue).SetGameMode(CustomGameMode.Standard);
            for (int i = 1; i <= ComboSlots; i++)
                TogetherRules.Add(ComboGroup(OptionTogether, "Together", i, "RoleCombo.IfA", "RoleCombo.ThenB", " → ", "RoleCombo.HintTogether"));
        }

        private static List<(CustomRoles a, CustomRoles b)> ActiveRules(OptionItem parent, List<List<FilterOptionItem>> rules, bool fromFirst)
        {
            var list = new List<(CustomRoles a, CustomRoles b)>();
            if (parent == null || !parent.GetBool() || Options.CurrentGameMode != CustomGameMode.Standard) return list;
            foreach (var group in rules)
            {
                var roles = new List<CustomRoles>();
                foreach (var o in group)
                {
                    var r = o.GetRole();
                    if (r != CustomRoles.NotAssigned && !roles.Contains(r)) roles.Add(r);
                }
                if (fromFirst)
                {
                    var first = group[0].GetRole();
                    if (first == CustomRoles.NotAssigned) continue;
                    foreach (var r in roles) if (r != first) list.Add((first, r));
                }
                else
                {
                    for (int x = 0; x < roles.Count; x++)
                        for (int y = x + 1; y < roles.Count; y++) list.Add((roles[x], roles[y]));
                }
            }
            return list;
        }

        public static List<List<CustomRoles>> MakeDraft(int players, int choices, bool fill, List<CustomRoles> reserved)
        {
            Modules.Craft.Apply();
            var kept = Main.RealOptionsData;
            Main.RealOptionsData = new OptionBackupData(GameOptionsManager.Instance.CurrentGameOptions);
            int impostors;
            List<CustomRoles> main;
            try
            {
                SelectAssignRoles();
                main = AssignRoleList.Where(r => r.IsStandardMain()).ToList();
                impostors = ImpostorCountOverride ?? Math.Min(PlayerCountComposition.CountedPlayers - 1, Main.RealOptionsData.GetInt(Int32OptionNames.NumImpostors));
            }
            finally
            {
                Main.RealOptionsData = kept;
                ImpostorCountOverride = null;
            }

            var slots = main.Select(r => (type: r.GetAssignRoleType(), role: IsSingle(r) ? r : CustomRoles.NotAssigned)).ToList();
            foreach (var r in reserved)
            {
                int at = slots.FindIndex(s => s.role == r);
                if (at < 0) at = slots.FindIndex(s => s.type == r.GetAssignRoleType());
                if (at >= 0) slots.RemoveAt(at);
            }
            impostors -= reserved.Count(r => r.GetAssignRoleType() == CustomRoleTypes.Impostor);
            for (int n = slots.Count(s => s.type == CustomRoleTypes.Impostor); n < Math.Min(impostors, players); n++) slots.Insert(0, (CustomRoleTypes.Impostor, CustomRoles.NotAssigned));
            slots = slots.OrderBy(s => s.type == CustomRoleTypes.Impostor ? 0 : 1).Take(players).ToList();
            int planned = slots.Count;
            while (slots.Count < players) slots.Add((CustomRoleTypes.Crewmate, CustomRoles.NotAssigned));

            var left = new Dictionary<CustomRoles, int>();
            foreach (var r in GetCandidateRoleList(1))
                if (IsSingle(r)) left[r] = left.GetValueOrDefault(r) + 1;
            foreach (var r in reserved.Concat(slots.Select(s => s.role)))
                if (left.ContainsKey(r)) left[r]--;

            var notTogether = ActiveRules(OptionNotTogether, NotTogetherRules, false);
            notTogether.AddRange(RoleRules(RoleWithout));
            var made = slots.Select(s => s.role == CustomRoles.NotAssigned ? new List<CustomRoles>() : new List<CustomRoles> { s.role }).ToList();
            var rand = IRandom.Instance;
            for (int round = 0; round < choices; round++)
                foreach (int i in Enumerable.Range(0, slots.Count).OrderBy(_ => rand.Next(int.MaxValue)))
                {
                    if (made[i].Count > round || i >= planned && !fill) continue;
                    var others = made.Where((_, k) => k != i).SelectMany(x => x).Concat(reserved).ToList();
                    var pool = left.Where(kv => kv.Value > 0 && kv.Key.GetAssignRoleType() == slots[i].type && !made[i].Contains(kv.Key) && !Conflicts(kv.Key, others, notTogether)).Select(kv => kv.Key).ToList();
                    if (pool.Count == 0) continue;
                    var role = pool[rand.Next(pool.Count)];
                    left[role]--;
                    made[i].Add(role);
                }
            for (int i = 0; i < made.Count; i++)
            {
                if (made[i].Count == 0) made[i].Add(slots[i].type == CustomRoleTypes.Impostor ? CustomRoles.Impostor : CustomRoles.Crewmate);
                made[i] = made[i].OrderBy(_ => rand.Next(int.MaxValue)).ToList();
            }
            return made;
        }

        private static bool Conflicts(CustomRoles role, IEnumerable<CustomRoles> present, List<(CustomRoles a, CustomRoles b)> notTogether)
            => notTogether.Any(r => (r.a == role && present.Contains(r.b)) || (r.b == role && present.Contains(r.a)));

        private static bool IsSingle(CustomRoles role) => !role.IsAttribute() && role.GetAssignUnitRolesArray().Length == 1;

        private static CustomRoles PickReplacement(CustomRoleTypes type, List<(CustomRoles a, CustomRoles b)> notTogether, HashSet<CustomRoles> banned)
        {
            var pool = AllMainRoles.Where(r => r.IsAssignable() && IsSingle(r) && r.GetChance() > 0 && r.GetAssignCount() > 0
                    && r.GetAssignRoleType() == type && !AssignRoleList.Contains(r) && !banned.Contains(r)
                    && (!Options.CustomRoleSpawnChances.TryGetValue(r, out var o) || ModeCatalog.Current.ShowsOption(o))
                    && !Conflicts(r, AssignRoleList, notTogether))
                .ToList();
            return pool.Count == 0 ? CustomRoles.NotAssigned : pool[IRandom.Instance.Next(pool.Count)];
        }

        private static void ApplyComboRules()
        {
            var notTogether = ActiveRules(OptionNotTogether, NotTogetherRules, false);
            var together = ActiveRules(OptionTogether, TogetherRules, true);
            foreach (var r in RoleRules(RoleWithout)) if (!notTogether.Contains(r)) notTogether.Add(r);
            foreach (var r in RoleRules(RoleWith)) if (!together.Contains(r)) together.Add(r);
            if (notTogether.Count == 0 && together.Count == 0) return;
            var rand = IRandom.Instance;
            var removed = new HashSet<CustomRoles>();

            foreach (var (a, b) in notTogether)
            {
                if (!AssignRoleList.Contains(a) || !AssignRoleList.Contains(b)) continue;
                bool keepA = together.Any(t => t.b == a && AssignRoleList.Contains(t.a));
                bool keepB = together.Any(t => t.b == b && AssignRoleList.Contains(t.a));
                var drop = keepA && !keepB ? b : keepB && !keepA ? a : rand.Next(2) == 0 ? a : b;
                int slots = AssignRoleList.RemoveAll(r => r == drop);
                removed.Add(drop);
                Logger.Info($"同時に出ない組 {a.Key()} / {b.Key()}: {drop.Key()} を抜く", "RoleCombo");
                if (!IsSingle(drop)) continue;
                for (int i = 0; i < slots; i++)
                {
                    var rep = PickReplacement(drop.GetAssignRoleType(), notTogether, removed);
                    if (rep == CustomRoles.NotAssigned) break;
                    AssignRoleList.Add(rep);
                    Logger.Info($"代わりに {rep.Key()}", "RoleCombo");
                }
            }

            int players = PlayerCountComposition.CountedPlayers;
            int impCap = (AssignMode == AssignAlgorithm.Random || PlayerCountComposition.IsOn) && AssignCount.TryGetValue(CustomRoleTypes.Impostor, out var ic)
                ? ic : Math.Min(players, Main.RealOptionsData.GetInt(Int32OptionNames.NumImpostors));
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var (a, b) in together)
                {
                    if (!AssignRoleList.Contains(a) || AssignRoleList.Contains(b)) continue;
                    if (!b.IsAttribute() && !IsSingle(b) && !Conflicts(b, AssignRoleList, notTogether))
                    {
                        var units = b.GetAssignUnitRolesArray();
                        var now = AssignRoleList.Where(r => !r.IsAttribute()).ToList();
                        int nowImps = now.Count(r => r.GetAssignRoleType() == CustomRoleTypes.Impostor);
                        int addImps = units.Count(r => r.GetAssignRoleType() == CustomRoleTypes.Impostor);
                        if (units.Length > 0 && nowImps + addImps <= impCap && now.Count - nowImps + units.Length - addImps <= players - impCap)
                        {
                            Logger.Info($"一緒に出る組 {a.Key()} → {b.Key()}: 空いた枠に組ごと足す", "RoleCombo");
                            AssignRoleList.AddRange(units);
                            foreach (var u in units)
                                if (AssignCount.ContainsKey(u.GetAssignRoleType())) AssignCount[u.GetAssignRoleType()]++;
                            continue;
                        }
                    }
                    if (!IsSingle(b) || Conflicts(b, AssignRoleList, notTogether))
                    {
                        Logger.Info($"一緒に出る組 {a.Key()} → {b.Key()}: {b.Key()} を入れられないので {a.Key()} を抜く", "RoleCombo");
                        AssignRoleList.RemoveAll(r => r == a);
                        continue;
                    }
                    var type = b.GetAssignRoleType();
                    var keep = new HashSet<CustomRoles>(together.Where(t => AssignRoleList.Contains(t.a)).SelectMany(t => new[] { t.a, t.b }));
                    var swap = Enumerable.Range(0, AssignRoleList.Count)
                        .Where(i => !AssignRoleList[i].IsAttribute() && IsSingle(AssignRoleList[i])
                            && AssignRoleList[i].GetAssignRoleType() == type && !keep.Contains(AssignRoleList[i]))
                        .ToList();
                    if (swap.Count > 0)
                    {
                        int i = swap[rand.Next(swap.Count)];
                        Logger.Info($"一緒に出る組 {a.Key()} → {b.Key()}: {AssignRoleList[i].Key()} を {b.Key()} に替える", "RoleCombo");
                        AssignRoleList[i] = b;
                        continue;
                    }
                    var mains = AssignRoleList.Where(r => !r.IsAttribute()).ToList();
                    int imps = mains.Count(r => r.GetAssignRoleType() == CustomRoleTypes.Impostor);
                    bool free = type == CustomRoleTypes.Impostor ? imps < impCap : mains.Count - imps < players - impCap;
                    if (free)
                    {
                        Logger.Info($"一緒に出る組 {a.Key()} → {b.Key()}: 空いた枠に {b.Key()} を足す", "RoleCombo");
                        AssignRoleList.Add(b);
                        if (AssignCount.ContainsKey(type)) AssignCount[type]++;
                    }
                    else
                    {
                        Logger.Info($"一緒に出る組 {a.Key()} → {b.Key()}: 枠が無いので {a.Key()} を抜く", "RoleCombo");
                        AssignRoleList.RemoveAll(r => r == a);
                    }
                }
            }
        }

        public static bool IsPresent(this CustomRoles role) => AssignRoleList.Any(x => x == role) || LaterAddOnList.Any(x => x == role);
        public static int GetRealCount(this CustomRoles role) => AssignRoleList.Count(x => x == role) + LaterAddOnList.Count(x => x == role);
        public static List<CustomRoles> GetAssignRoleList() => new(AssignRoleList);
    }
    public class RoleAssignInfo
    {
        public RoleAssignInfo(CustomRoles role, CustomRoleTypes roleType)
        {
            AssignRoleType = roleType;
            IsInitiallyAssignableCallBack = () => true;
            AssignCountRule =
                new(1, 15, 1);
            AssignUnitRoles =
                Enumerable.Repeat(role, AssignCountRule.Step).ToArray();
        }
        public CustomRoleTypes AssignRoleType { get; init; }
        public Func<bool> IsInitiallyAssignableCallBack { get; init; }
        public bool IsInitiallyAssignable => IsInitiallyAssignableCallBack.Invoke();
        public IntegerValueRule AssignCountRule { get; init; }
        public int AssignUnitCount => AssignCountRule.Step;
        public CustomRoles[] AssignUnitRoles { get; init; }
        public Func<CustomRoles[]> AssignUnitRolesGetter { get; init; }
        public bool AssignWholeCountAsUnit { get; init; }
    }
}