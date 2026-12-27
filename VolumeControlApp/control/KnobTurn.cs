namespace VolumeControlApp.Controls;

/// <summary>Turns a finger going round a knob into a change of its position.</summary>
public static class KnobTurn
{
    private const double Sweep = 270; // degrees from the lowest to the highest value, as drawn

    /// <summary>Change of the 0–1 position; clockwise is up. Null close to the middle, where the direction says nothing.</summary>
    public static double? Change(double fromX, double fromY, double toX, double toY, double size)
    {
        var middle = size / 2;
        double ax = fromX - middle, ay = fromY - middle, bx = toX - middle, by = toY - middle;
        var tooClose = size * 0.1;
        if (Math.Sqrt(ax * ax + ay * ay) < tooClose || Math.Sqrt(bx * bx + by * by) < tooClose) return null;
        // The screen's Y axis points down, so a positive angle is clockwise. Atan2 of cross and dot never jumps at ±180°.
        return Math.Atan2(ax * by - ay * bx, ax * bx + ay * by) * 180 / Math.PI / Sweep;
    }
}
