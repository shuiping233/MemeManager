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
    /// 在四个方向中选择溢出最小的位置；首选方向能完整放下时优先使用。
    /// 返回 Popup 的 (x, y) 以及实际采用的方向（DIP 坐标）。
    /// </summary>
    public static (double x, double y, Placement actual) PlacePopup(
        Rect anchor,
        double popupWidth,
        double popupHeight,
        Rect workArea,
        Placement preferredPlacement)
    {
        Candidate? best = null;
        double bestOverflow = double.PositiveInfinity;

        foreach (var placement in GetPreferenceOrder(preferredPlacement))
        {
            var candidate = CreateCandidate(placement, anchor, popupWidth, popupHeight);
            double overflow = GetOverflow(candidate.X, candidate.Y, popupWidth, popupHeight, workArea);
            if (overflow < bestOverflow)
            {
                best = candidate;
                bestOverflow = overflow;
            }
        }

        var result = best!.Value;
        double x = Clamp(result.X, workArea.X, Math.Max(workArea.X, workArea.Right - popupWidth));
        double y = Clamp(result.Y, workArea.Y, Math.Max(workArea.Y, workArea.Bottom - popupHeight));
        return (x, y, result.Placement);
    }

    private static Candidate CreateCandidate(
        Placement placement,
        Rect anchor,
        double popupWidth,
        double popupHeight)
    {
        const double gap = 8;
        double overlapX = anchor.X + (anchor.Width - popupWidth) / 2;

        return placement switch
        {
            Placement.Above => new Candidate(placement, overlapX, anchor.Y - popupHeight - gap),
            Placement.Below => new Candidate(placement, overlapX, anchor.Bottom + gap),
            Placement.Right => new Candidate(placement, anchor.Right + gap, anchor.Y),
            Placement.Left => new Candidate(placement, anchor.X - popupWidth - gap, anchor.Y),
            _ => new Candidate(Placement.Below, overlapX, anchor.Bottom + gap)
        };
    }

    private static Placement[] GetPreferenceOrder(Placement preferredPlacement) => preferredPlacement switch
    {
        Placement.Above => new[] { Placement.Above, Placement.Below, Placement.Right, Placement.Left },
        Placement.Below => new[] { Placement.Below, Placement.Above, Placement.Right, Placement.Left },
        Placement.Right => new[] { Placement.Right, Placement.Left, Placement.Above, Placement.Below },
        Placement.Left => new[] { Placement.Left, Placement.Right, Placement.Above, Placement.Below },
        _ => new[] { Placement.Above, Placement.Below, Placement.Right, Placement.Left }
    };

    private static double GetOverflow(double x, double y, double w, double h, Rect area)
    {
        double horizontal = Math.Max(0, area.X - x) + Math.Max(0, x + w - area.Right);
        double vertical = Math.Max(0, area.Y - y) + Math.Max(0, y + h - area.Bottom);
        return horizontal + vertical;
    }

    private static double Clamp(double v, double min, double max)
        => v < min ? min : (v > max ? max : v);

    private readonly record struct Candidate(Placement Placement, double X, double Y);
}
