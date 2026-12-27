using System;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public abstract class RoleAnimView
{
    public const float Aspect = 2.9f;

    public abstract void Show(CustomRoles role);
    public abstract void Draw(Rect rect);
    public abstract bool Paused { get; set; }
    public abstract void Skip(int delta);
    public abstract CustomRoles Role { get; }
    public abstract void Release();

    private static RoleAnimView view;

    public static bool Installed => Packs.IsLoaded(Packs.Anim);
    public static bool On { get => Main.RoleAnim?.Value != false; set { if (Main.RoleAnim != null) Main.RoleAnim.Value = value; } }

    public static RoleAnimView Now
    {
        get
        {
            if (!On || !Installed) return null;
            if (view != null) return view;
            var type = Packs.AllTypes.FirstOrDefault(t => !t.IsAbstract && t.IsSubclassOf(typeof(RoleAnimView)));
            return type == null ? null : view = (RoleAnimView)Activator.CreateInstance(type);
        }
    }

    public static void Close() => view?.Release();
}
