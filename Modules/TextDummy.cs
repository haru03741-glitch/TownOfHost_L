using UnityEngine;

using TownOfHostL.Core;

namespace TownOfHostL.Modules;

/// <summary>何度も出し入れする絵の置き物 (ドリル・振り抜きの扇など)。使わない間はマップの外に置く</summary>
public sealed class TextDummy
{
    private static readonly Vector2 ParkPosition = new(50f, 50f);
    private CustomNetObject cno = CustomNetObject.Create("", ParkPosition);
    private string shown = "";

    public bool IsReady => cno is { IsLive: true };
    public void Show(string text)
    {
        text ??= "";
        if (text == shown) return;
        shown = text;
        cno?.ChangeSprite(text);
    }
    public void MoveTo(Vector2 position)
    {
        if (cno == null || Vector2.Distance(cno.Position, position) < 0.02f) return;
        cno.MoveTo(position);
    }
    public void Park()
    {
        Show("");
        MoveTo(ParkPosition);
    }
    public void Remove()
    {
        cno?.Despawn();
        cno = null;
    }
}
