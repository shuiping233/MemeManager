using Windows.Foundation;

namespace MemeManager.Views;

/// <summary>Popup 相对锚点的摆放方向。</summary>
public enum Placement
{
    Above,
    Below,
    Left,
    Right,
}

internal static class PopupPlacementHelper
{
    /// <summary>
    /// 把预览 Popup 放在锚点矩形(anchor)的指定方向，并保证整体不超出屏幕(workArea)。
    /// 返回 Popup 的 (x, y) 以及实际采用的方向（DIP 坐标）。
    /// </summary>
    public static (double x, double y, Placement actual) PlacePopup(
        Rect anchor,
        double popupWidth,
        double popupHeight,
        Rect workArea,
        Placement preferredPlacement)
    {
        double above = anchor.Y - popupHeight - 8;
        double below = anchor.Bottom + 8;
        double left = anchor.X;
        double right = anchor.Right + 8;
        double overlapX = anchor.X + (anchor.Width - popupWidth) / 2;

        double x = overlapX;
        double y = below;
        var actual = Placement.Below;

        switch (preferredPlacement)
        {
            case Placement.Above:
                y = above; actual = Placement.Above;
                break;
            case Placement.Below:
                y = below; actual = Placement.Below;
                break;
            case Placement.Right:
                x = right; y = anchor.Y; actual = Placement.Right;
                break;
            case Placement.Left:
                x = anchor.X - popupWidth - 8; y = anchor.Y; actual = Placement.Left;
                break;
        }

        if (!Fits(x, y, popupWidth, popupHeight, workArea))
        {
            if (actual == Placement.Above && Fits(overlapX, below, popupWidth, popupHeight, workArea))
            {
                x = overlapX; y = below; actual = Placement.Below;
            }
            else if (actual == Placement.Below && Fits(overlapX, above, popupWidth, popupHeight, workArea))
            {
                x = overlapX; y = above; actual = Placement.Above;
            }
            else if (actual == Placement.Right && Fits(anchor.X - popupWidth - 8, anchor.Y, popupWidth, popupHeight, workArea))
            {
                x = anchor.X - popupWidth - 8; y = anchor.Y; actual = Placement.Left;
            }
            else if (actual == Placement.Left && Fits(right, anchor.Y, popupWidth, popupHeight, workArea))
            {
                x = right; y = anchor.Y; actual = Placement.Right;
            }
        }

        x = Clamp(x, workArea.X, Math.Max(workArea.X, workArea.Right - popupWidth));
        y = Clamp(y, workArea.Y, Math.Max(workArea.Y, workArea.Bottom - popupHeight));

        return (x, y, actual);
    }

    private static bool Fits(double x, double y, double w, double h, Rect area)
        => x >= area.X && y >= area.Y
        && x + w <= area.Right && y + h <= area.Bottom;

    private static double Clamp(double v, double min, double max)
        => v < min ? min : (v > max ? max : v);
}
