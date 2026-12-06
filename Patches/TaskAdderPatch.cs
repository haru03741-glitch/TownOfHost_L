using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Roles.Core;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(TaskAdderGame), nameof(TaskAdderGame.ShowFolder))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class ShowFolderPatch
    {
        private static TaskFolder CustomRolesFolder;
        public static void Prefix(TaskAdderGame __instance, [HarmonyArgument(0)] TaskFolder taskFolder)
        {
            if (__instance.Root == taskFolder && CustomRolesFolder == null)
            {
                TaskFolder rolesFolder = UnityEngine.Object.Instantiate<TaskFolder>(
                    __instance.RootFolderPrefab,
                    __instance.transform
                );
                rolesFolder.gameObject.SetActive(false);
                rolesFolder.FolderName = Main.ModName;
                CustomRolesFolder = rolesFolder;
                __instance.Root.SubFolders.Add(rolesFolder);
            }
        }
        public static void Postfix(TaskAdderGame __instance, [HarmonyArgument(0)] TaskFolder taskFolder)
        {
            Logger.Info("Opened " + taskFolder.FolderName, "TaskFolder");
            float xCursor = 0f;
            float yCursor = 0f;
            float maxHeight = 0f;

            if (CustomRolesFolder != null && CustomRolesFolder.FolderName == taskFolder.FolderName)
            {
                // LINQなしでCrewmateを取得
                RoleBehaviour crewBehaviour = null;
                foreach (var role in DestroyableSingleton<RoleManager>.Instance.AllRoles)
                {
                    if (role.Role == RoleTypes.Crewmate)
                    {
                        crewBehaviour = role;
                        break;
                    }
                }

                foreach (var cRole in CustomRolesHelper.AllRoles)
                {
                    if (cRole.AliasOf() != CustomRoles.NotAssigned) continue;
                    /*if(cRole == CustomRoles.Crewmate ||
                        cRole == CustomRoles.Impostor ||
                        cRole == CustomRoles.Scientist ||
                        cRole == CustomRoles.Engineer ||
                        cRole == CustomRoles.GuardianAngel ||
                        cRole == CustomRoles.Shapeshifter
                    ) continue;*/

                    TaskAddButton button = UnityEngine.Object.Instantiate<TaskAddButton>(__instance.RoleButton);
                    button.Text.text = Utils.GetRoleName(cRole);
                    __instance.AddFileAsChild(CustomRolesFolder, button, ref xCursor, ref yCursor, ref maxHeight);

                    var roleBehaviour = new RoleBehaviour
                    {
                        Role = (RoleTypes)cRole + 1000
                    };
                    button.Role = roleBehaviour;

                    var roleColor = Utils.GetRoleColor(cRole);
                    button.FileImage.color = roleColor;
                    button.RolloverHandler.OutColor = roleColor;
                    button.RolloverHandler.OverColor = new Color(roleColor.r * 0.5f, roleColor.g * 0.5f, roleColor.b * 0.5f);
                }
            }
        }

    }

    [HarmonyPatch(typeof(TaskAddButton), nameof(TaskAddButton.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class TaskAddButtonUpdatePatch
    {
        public static bool Prefix(TaskAddButton __instance)
        {
            try
            {
                if ((int)__instance.Role.Role >= 1000)
                {
                    var PlayerCustomRole = PlayerControl.LocalPlayer.GetCustomRole();
                    CustomRoles FileCustomRole = (CustomRoles)__instance.Role.Role - 1000;
                    ((Renderer)__instance.Overlay).enabled = PlayerCustomRole == FileCustomRole;
                }
            }
            catch { }
            return true;
        }
    }
    // 役職のファイルの Role は Unity に無い RoleBehaviour (new で作った物) なので、本編の Start はタスクのファイルとして扱い、
    // FindTaskByType で NullReferenceException を出す (役職の数だけ)。Start で決める物は無く、選ばれている印は Update の前置で付ける
    [HarmonyPatch(typeof(TaskAddButton), nameof(TaskAddButton.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class TaskAddButtonStartPatch
    {
        public static bool Prefix(TaskAddButton __instance)
        {
            try
            {
                // Unity の == は new で作った物も null と答えるので、参照で見る
                var role = __instance.Role;
                return role is null || (int)role.Role < 1000;
            }
            catch { return true; }
        }
    }
    [HarmonyPatch(typeof(TaskAddButton), nameof(TaskAddButton.AddTask))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class AddTaskButtonPatch
    {
        public static bool Prefix(TaskAddButton __instance)
        {
            try
            {
                if ((int)__instance.Role.Role >= 1000)
                {
                    CustomRoles FileCustomRole = (CustomRoles)__instance.Role.Role - 1000;
                    PlayerControl.LocalPlayer.RpcSetCustomRole(FileCustomRole);
                    PlayerControl.LocalPlayer.RpcSetRole(FileCustomRole.GetRoleTypes());
                    return false;
                }
            }
            catch { }
            return true;
        }
    }
}