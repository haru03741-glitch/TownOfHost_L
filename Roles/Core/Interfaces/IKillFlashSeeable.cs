namespace TownOfHostL.Roles.Core.Interfaces;

public interface IKillFlashSeeable
{
    // 戻り値の型が違うと実装にならず、この既定が黙って使われる
    public bool CheckKillFlash(MurderInfo info) => true;
}
