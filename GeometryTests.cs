using System;
using System.Drawing;
class GeometryTests {
    static void Expect(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static void Main() {
        Expect(Selection.Bounds(new Point(8,20),new Point(-50,-30))==new Rectangle(-50,-30,58,50),"reverse drag crosses negative origin");
        Expect(Selection.Bounds(Point.Empty,new Point(0,50)).IsEmpty,"empty selection rejected");
        Expect(Selection.Bounds(new Point(-20,5),new Point(-19,6))==new Rectangle(-20,5,1,1),"single physical pixel");
    }
}
