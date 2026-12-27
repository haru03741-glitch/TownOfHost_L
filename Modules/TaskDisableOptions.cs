using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL
{
    /// 分類と見出しは Endless Host Roles (Gurge44/EndlessHostRoles) のタスク無効化による。
    public static class TaskDisableOptions
    {
        private static readonly (string group, TaskTypes[] tasks)[] Groups =
        {
            ("DisableShortTasks", new[]
            {
                TaskTypes.VentCleaning, TaskTypes.CalibrateDistributor, TaskTypes.ChartCourse, TaskTypes.StabilizeSteering,
                TaskTypes.CleanO2Filter, TaskTypes.UnlockManifolds, TaskTypes.PrimeShields, TaskTypes.MeasureWeather,
                TaskTypes.BuyBeverage, TaskTypes.AssembleArtifact, TaskTypes.SortSamples, TaskTypes.ProcessData,
                TaskTypes.RunDiagnostics, TaskTypes.RepairDrill, TaskTypes.AlignTelescope, TaskTypes.RecordTemperature,
                TaskTypes.FillCanisters, TaskTypes.MonitorOxygen, TaskTypes.StoreArtifacts, TaskTypes.PutAwayPistols,
                TaskTypes.PutAwayRifles, TaskTypes.MakeBurger, TaskTypes.CleanToilet, TaskTypes.Decontaminate,
                TaskTypes.SortRecords, TaskTypes.FixShower, TaskTypes.PickUpTowels, TaskTypes.PolishRuby,
                TaskTypes.DressMannequin, TaskTypes.RoastMarshmallow, TaskTypes.CollectSamples, TaskTypes.ReplaceParts,
            }),
            ("DisableCommonTasks", new[]
            {
                TaskTypes.SwipeCard, TaskTypes.FixWiring, TaskTypes.EnterIdCode, TaskTypes.InsertKeys,
                TaskTypes.ScanBoardingPass, TaskTypes.CollectVegetables, TaskTypes.MineOres, TaskTypes.ExtractFuel,
                TaskTypes.CatchFish, TaskTypes.PolishGem, TaskTypes.HelpCritter, TaskTypes.HoistSupplies,
            }),
            ("DisableLongTasks", new[]
            {
                TaskTypes.SubmitScan, TaskTypes.UnlockSafe, TaskTypes.StartReactor, TaskTypes.ResetBreakers,
                TaskTypes.AlignEngineOutput, TaskTypes.InspectSample, TaskTypes.EmptyChute, TaskTypes.ClearAsteroids,
                TaskTypes.WaterPlants, TaskTypes.OpenWaterways, TaskTypes.ReplaceWaterJug, TaskTypes.RebootWifi,
                TaskTypes.DevelopPhotos, TaskTypes.RewindTapes, TaskTypes.StartFans, TaskTypes.FixAntenna,
                TaskTypes.BuildSandcastle, TaskTypes.CrankGenerator, TaskTypes.MonitorMushroom, TaskTypes.PlayVideogame,
                TaskTypes.TuneRadio, TaskTypes.TestFrisbee, TaskTypes.LiftWeights, TaskTypes.CollectShells,
            }),
            ("DisableOtherTasks", new[]
            {
                TaskTypes.UploadData, TaskTypes.EmptyGarbage, TaskTypes.FuelEngines, TaskTypes.DivertPower,
                TaskTypes.FixWeatherNode,
            }),
        };

        private static readonly Dictionary<TaskTypes, OptionItem> byTask = new();

        public static void Create(OptionItem parent)
        {
            byTask.Clear();
            foreach (var (groupName, tasks) in Groups)
            {
                var group = StringOptionItem.Create(groupName, new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
                    .SetParent(parent)
                    .SetColor(Color.green)
                    .SetGameMode(CustomGameMode.All);
                foreach (var task in tasks)
                {
                    var t = task;
                    byTask[t] = StringOptionItem.Create("DisableTask." + t, new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
                        .SetParent(group)
                        .SetOptionName(() => TranslationController.InstanceExists ? TranslationController.Instance.GetString(t) : t.ToString())
                        .SetGameMode(CustomGameMode.All);
                }
            }
        }

        public static bool IsDisabled(TaskTypes task)
            => byTask.TryGetValue(task, out var opt) && opt.GetBool();
    }
}
