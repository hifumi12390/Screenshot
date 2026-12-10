using System;
using System.Drawing;
internal static class Selection {
    internal static Rectangle Bounds(Point a, Point b) {
        if (a.X == b.X || a.Y == b.Y) return Rectangle.Empty;
        return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
    }
}
