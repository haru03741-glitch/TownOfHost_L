namespace TownOfHostL.Roles.Core.Interfaces;

public interface IMeetingTimeAlterable
{
    /// <summary>
    /// 死亡時に変更した会議時間を元に戻すかどうか<br/>
    /// get-onlyプロパティなので注意 ( ｢=｣で書くと別物になります )
    /// </summary>
    public bool RevertOnDie { get; }
    public int CalculateMeetingTimeDelta();
}
