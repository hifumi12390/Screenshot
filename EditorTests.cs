using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

internal static class EditorTests
{
    private static void Need(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static EditorDocument Blank()
    {
        using (var input = new Bitmap(64, 48))
        {
            using (var graphics = Graphics.FromImage(input)) graphics.Clear(Color.White);
            return new EditorDocument(input);
        }
    }

    private static int Pixel(EditorDocument doc, int x, int y)
    {
        using (var image = doc.Render()) return image.GetPixel(x, y).ToArgb();
    }

    private static void ShapePreviewDoesNotChangeDocument()
    {
        using(var doc=Blank())using(var preview=new Bitmap(70,60)){
            doc.Add(EditKind.Rect,new[]{new Point(5,5),new Point(15,15)},Color.Red,1,Color.Red);
            doc.Redact(new[]{new Rectangle(26,8,3,4)});
            using(var g=Graphics.FromImage(preview))doc.DrawShapePreview(g,new Rectangle(2,3,64,48),0,new Point(20,0),null);
            Need(preview.GetPixel(12,13).ToArgb()==Color.White.ToArgb(),"dragged image must not retain the old fill");
            Need(preview.GetPixel(34,13).ToArgb()==Color.Red.ToArgb(),"preview renders the moved fill");
            Need(preview.GetPixel(29,13).ToArgb()==Color.Black.ToArgb(),"preview still paints redaction over the moved fill");
            using(var g=Graphics.FromImage(preview))doc.DrawShapePreview(g,new Rectangle(2,3,64,48),0,Point.Empty,new Rectangle(5,5,14,17));
            Need(preview.GetPixel(20,22).ToArgb()==Color.Red.ToArgb(),"preview renders the resized fill");
            Need(Pixel(doc,10,10)==Color.Red.ToArgb()&&Pixel(doc,32,10)==Color.White.ToArgb(),"preview must not change export pixels");
            Need(doc.Undo()&&doc.ShapeBounds(0)==new Rectangle(5,5,10,10),"preview must not commit undo history");
        }
    }

    private static void ShapePreviewMasksBeforeDownsampling()
    {
        using(var source=new Bitmap(20,20))using(var current=new Bitmap(8,8))using(var expected=new Bitmap(8,8)){
            using(var g=Graphics.FromImage(source)) { g.Clear(Color.White);g.FillRectangle(Brushes.Red,7,7,5,5); }
            using(var doc=new EditorDocument(source)){
                doc.Crop(new Rectangle(2,2,16,16));
                doc.Add(EditKind.Rect,new[]{new Point(0,0),new Point(2,2)},Color.Blue,1,Color.Blue);
                int shape=doc.HitShape(new Point(1,1),0);
                doc.Redact(new[]{new Rectangle(5,5,5,5)});
                var viewport=new Rectangle(0,0,8,8);
                using(var g=Graphics.FromImage(current))doc.DrawShapePreview(g,viewport,shape,new Point(13,13),null);
                Need(doc.MoveShape(shape,new Point(13,13)),"test shape moves");
                using(var frame=doc.Render())using(var g=Graphics.FromImage(expected)){
                    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(frame,viewport);
                }
                for(int y=1;y<6;y++)for(int x=1;x<6;x++)
                    Need(current.GetPixel(x,y).ToArgb()==expected.GetPixel(x,y).ToArgb(),"scaled drag preview differs around redaction at "+x+","+y);
            }
        }
    }

    private static void RotationChangesPixelsAndHitTestingWithoutMovingCenter()
    {
        using(var doc=Blank()){
            doc.Add(EditKind.Rect,new[]{new Point(12,17),new Point(36,23)},Color.Red,1,Color.Red);
            Need(!doc.RotateShape(0,float.NaN)&&!doc.RotateShape(0,360),"invalid or full-turn rotation must not add history");
            Need(doc.RotateShape(0,90),"rotate selected shape about its center");
            Need(doc.ShapeBounds(0)==new Rectangle(12,17,24,6),"unrotated geometry remains stable");
            Need(Pixel(doc,24,10)==Color.Red.ToArgb()&&Pixel(doc,15,20)==Color.White.ToArgb(),"export uses rotated pixels");
            Need(doc.HitShape(new Point(24,10),0)==0&&doc.HitShape(new Point(15,20),0)==-1,"selection uses rotated geometry");
            Need(doc.MoveShape(0,new Point(2,0))&&doc.ShapeAngle(0)==90,"move preserves rotation");
            Need(doc.ResizeShape(0,new Rectangle(12,17,20,6))&&doc.ShapeAngle(0)==90,"resize preserves rotation");
            Need(doc.Undo()&&doc.Undo()&&doc.Undo()&&doc.ShapeAngle(0)==0&&Pixel(doc,15,20)==Color.Red.ToArgb(),"Undo restores original orientation");
            Need(doc.Redo()&&doc.ShapeAngle(0)==90,"Redo restores rotated state");
        }
    }

    private static void RotatedLinePreviewMatchesCroppedExport()
    {
        foreach(bool horizontal in new[]{true,false})using(var doc=Blank()){
            var a=new Point(12,12);var b=horizontal?new Point(32,12):new Point(12,32);
            doc.Add(EditKind.Line,new[]{a,b},Color.Red,2);
            Need(doc.Crop(new Rectangle(3,4,35,34)),"crop before line rotation");
            var geometry=doc.ShapeGeometry(0);
            Need(geometry.Location==new PointF(9,8)&&(horizontal?geometry.Height:geometry.Width)==0,"line control geometry retains its true collapsed axis after crop");
            var area=new Rectangle(0,0,17,16);
            using(var preview=new Bitmap(area.Width,area.Height))using(var g=Graphics.FromImage(preview)){
                doc.DrawShapePreview(g,area,0,Point.Empty,null,37);
                Need(doc.ShapeAngle(0)==0,"preview must not commit a rotation");
                Need(doc.RotateShape(0,37),"commit arbitrary line rotation");
                using(var exported=doc.Render())using(var scaled=new Bitmap(area.Width,area.Height))using(var target=Graphics.FromImage(scaled)){
                    target.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    target.DrawImage(exported,area);
                    for(int y=0;y<area.Height;y++)for(int x=0;x<area.Width;x++)Need(preview.GetPixel(x,y)==scaled.GetPixel(x,y),"scaled rotated line preview must match committed pixels");
                }
            }
        }
    }

    private static void RasterOwnership()
    {
        using (var input = new Bitmap(12, 8))
        {
            var original = Color.FromArgb(128, 17, 43, 97);
            input.SetPixel(3, 2, original);
            using (var doc = new EditorDocument(input))
            {
                Need(doc.Size == new Size(12, 8), "original size");
                input.SetPixel(3, 2, Color.Blue);
                using (var output = doc.Render())
                {
                    Need(output.GetPixel(3, 2).ToArgb() == original.ToArgb(), "source clone preserves straight ARGB");
                    output.SetPixel(3, 2, Color.Red);
                }
                Need(Pixel(doc, 3, 2) == original.ToArgb(), "render returns an independent bitmap");
            }
            Need(input.GetPixel(3, 2).ToArgb() == Color.Blue.ToArgb(), "caller owns input");
        }
    }

    private static void Run(Action test)
    {
        test();
        Console.WriteLine("PASS " + test.Method.Name);
    }

    private static void DrawUsesOwnedPoints()
    {
        using (var doc = Blank())
        {
            var points = new[] { new Point(4, 6), new Point(15, 6), new Point(15, 16) };
            doc.Add(EditKind.Pen, points, Color.Red, 4);
            points[1] = new Point(45, 45);
            Need(Pixel(doc, 10, 6) == Color.Red.ToArgb(), "pen follows the intermediate point");
            Need(Pixel(doc, 30, 30) == Color.White.ToArgb(), "caller's point mutations must not affect the document");
            doc.Add(EditKind.Pen, new[] { new Point(2, 28) }, Color.Blue, 6);
            Need(Pixel(doc, 2, 28) == Color.Blue.ToArgb(), "one-point pen stroke");
        }
    }

    private static void HistoryBranches()
    {
        using (var doc = Blank())
        {
            Need(!doc.CanUndo && !doc.CanRedo && !doc.Undo() && !doc.Redo(), "empty history");
            doc.Add(EditKind.Line, new[] { new Point(4, 8), new Point(32, 8) }, Color.Blue, 4);
            Need(doc.CanUndo && !doc.CanRedo, "add pushes undo");
            Need(doc.Undo() && doc.CanRedo && Pixel(doc, 12, 8) == Color.White.ToArgb(), "undo draw");
            Need(doc.Redo() && !doc.CanRedo && Pixel(doc, 12, 8) == Color.Blue.ToArgb(), "redo draw");
            Need(doc.Undo(), "undo before branching");
            doc.Add(EditKind.Line, new Point[0], Color.Blue, 4);
            Need(doc.CanRedo, "empty input does not discard redo");
            doc.Add(EditKind.Line, new[] { new Point(4, 8), new Point(32, 8) }, Color.Green, 4);
            Need(!doc.CanRedo && !doc.Redo() && Pixel(doc, 12, 8) == Color.Green.ToArgb(), "new edit discards redo");
        }
    }

    private static void GeometricMarksRender()
    {
        using (var doc = Blank())
        {
            doc.Add(EditKind.Rect, new[] { new Point(19, 16), new Point(3, 4) }, Color.Red, 3);
            doc.Add(EditKind.Ellipse, new[] { new Point(25, 4), new Point(45, 20) }, Color.Blue, 3);
            doc.Add(EditKind.Arrow, new[] { new Point(4, 31), new Point(38, 31) }, Color.Green, 4);
            Need(Pixel(doc, 11, 4) == Color.Red.ToArgb(), "reverse-drag rectangle outline");
            Need(Pixel(doc, 11, 10) == Color.White.ToArgb(), "rectangle interior is unpainted");
            Need(Pixel(doc, 35, 4) == Color.Blue.ToArgb(), "ellipse outline");
            Need(Pixel(doc, 35, 12) == Color.White.ToArgb(), "ellipse interior is unpainted");
            Need(Pixel(doc, 18, 31) == Color.Green.ToArgb(), "arrow shaft");
            Need(Pixel(doc, 31, 27) == Color.Green.ToArgb(), "arrowhead extends off the shaft");
        }
    }

    private static void HighlighterStaysTranslucent()
    {
        using (var doc = Blank())
        {
            doc.Add(EditKind.Highlighter, new[] { new Point(5, 10), new Point(34, 10), new Point(5, 10) },
                Color.Yellow, 8);
            var shaded = Color.FromArgb(Pixel(doc, 20, 10));
            Need(shaded.A == 255 && shaded.R == 255 && shaded.G == 255 && shaded.B > 0 && shaded.B < 255,
                "highlighter blends opaque input color translucently");
        }
    }

    private static void HistoryIsBounded()
    {
        using (var doc = Blank())
        {
            for (int i = 0; i < 160; i++) doc.Add(EditKind.Pen, new[] { new Point(i == 0 ? 5 : 20, 10) }, Color.Red, 4);
            int count = 0;
            while (doc.Undo()) count++;
            Need(count == 128, "only the latest 128 history actions are retained");
            Need(Pixel(doc, 5, 10) == Color.Red.ToArgb(), "trimming undo history preserves earlier active marks");
        }
    }

    private static void CropKeepsRasterAndMarksAligned()
    {
        using (var input = new Bitmap(20, 16))
        {
            var sample = Color.FromArgb(127, 18, 41, 82);
            input.SetPixel(5, 7, sample);
            using (var doc = new EditorDocument(input))
            {
                doc.Add(EditKind.Line, new[] { new Point(0, 10), new Point(13, 10) }, Color.Blue, 2);
                Need(!doc.Crop(new Rectangle(-3, -3, 50, 50)), "full-size crop is a no-op");
                Need(!doc.Crop(new Rectangle(20, 0, 10, 10)), "outside crop is a no-op");
                Need(doc.Crop(new Rectangle(4, 5, 30, 30)) && doc.Size == new Size(16, 11), "crop clips to image size");
                Need(Pixel(doc, 1, 2) == sample.ToArgb(), "crop preserves exact source color and alpha");
                Need(Pixel(doc, 4, 5) == Color.Blue.ToArgb(), "existing marks translate with the crop");
                doc.Add(EditKind.Pen, new[] { new Point(10, 8) }, Color.Red, 4);
                Need(Pixel(doc, 10, 8) == Color.Red.ToArgb(), "new marks are crop-local");
                Need(doc.Undo() && doc.Undo() && doc.Size == input.Size, "undo restores original size");
                Need(Pixel(doc, 8, 10) == Color.Blue.ToArgb(), "undo crop restores marks to original positions");
                Need(doc.Redo() && doc.Redo() && Pixel(doc, 10, 8) == Color.Red.ToArgb(), "redo restores crop and subsequent marks");
                Need(doc.Crop(new Rectangle(1, 2, 4, 4)) && Pixel(doc, 0, 0) == sample.ToArgb(), "nested crops compose");
            }
        }
    }

    private static void RedactionRasterizesAtomically()
    {
        using (var doc = Blank())
        {
            var areas = new[] { new Rectangle(2, 3, 8, 6), new Rectangle(24, 3, 8, 6), new Rectangle(-2, 15, 4, 1) };
            Need(!doc.Redact(new[] { Rectangle.Empty, new Rectangle(64, 0, 3, 4) }) && !doc.CanUndo, "empty masks leave no action");
            Need(doc.Redact(areas), "add a mask batch");
            areas[0] = Rectangle.Empty;
            Need(Pixel(doc, 2, 3) == Color.Black.ToArgb() && Pixel(doc, 31, 8) == Color.Black.ToArgb(), "mask covers exactly its owned pixel rectangles");
            Need(Pixel(doc, 0, 15) == Color.Black.ToArgb() && Pixel(doc, 2, 15) == Color.White.ToArgb(), "mask clips to the canvas");
            Need(Pixel(doc, 10, 3) == Color.White.ToArgb() && Pixel(doc, 31, 9) == Color.White.ToArgb(), "right and bottom edges are exclusive");
            Need(doc.Undo() && !doc.CanUndo && Pixel(doc, 2, 3) == Color.White.ToArgb() && Pixel(doc, 31, 8) == Color.White.ToArgb(), "one undo removes the batch");
            Need(doc.Redo(), "redo restores the batch");
            doc.Add(EditKind.Line, new[] { new Point(0, 6), new Point(36, 6) }, Color.Red, 4);
            Need(doc.Crop(new Rectangle(5, 3, 28, 32)), "crop overlaps existing masks");
            using (var output = doc.Render())
            using (var stream = new MemoryStream())
            {
                output.Save(stream, ImageFormat.Png);
                stream.Position = 0;
                using (var exported = new Bitmap(stream))
                {
                    Need(exported.GetPixel(0, 3).ToArgb() == Color.Black.ToArgb(), "cropped masks are opaque black in PNG");
                    Need(exported.GetPixel(18, 3).ToArgb() == Color.Red.ToArgb(), "ordinary mark is visible outside mask");
                    Need(exported.GetPixel(19, 3).ToArgb() == Color.Black.ToArgb(), "later annotation cannot overpaint mask");
                }
            }
        }
    }

    private static void ManualRedactionIgnoresColor()
    {
        using (var doc = Blank())
        {
            doc.Add(EditKind.Redact, new[] { new Point(9, 9), new Point(3, 3) }, Color.Transparent, 0);
            Need(Pixel(doc, 3, 3) == Color.Black.ToArgb(), "manual redaction cannot become transparent or colored");
            Need(doc.Undo() && Pixel(doc, 3, 3) == Color.White.ToArgb(), "manual mask undo");
        }
    }

    private static void IndexedRasterCanBeEdited()
    {
        using (var input = new Bitmap(12, 8, PixelFormat.Format8bppIndexed))
        using (var doc = new EditorDocument(input))
        {
            Need(Pixel(doc, 11, 7) == input.GetPixel(11, 7).ToArgb(), "indexed source keeps palette color");
            doc.Add(EditKind.Pen, new[] { new Point(3, 3) }, Color.Red, 4);
            Need(Pixel(doc, 3, 3) == Color.Red.ToArgb(), "annotation renders on indexed source");
        }
    }

    private static void EraserRemovesTopmostStrokeOnly()
    {
        using (var doc = Blank())
        {
            doc.Add(EditKind.Pen, new[] { new Point(4, 10), new Point(40, 10) }, Color.Red, 4);
            doc.Add(EditKind.Line, new[] { new Point(4, 10), new Point(40, 10) }, Color.Blue, 4);
            Need(doc.Erase(new Point(20, 14), 3), "eraser tolerance applies beyond stroke width");
            Need(Pixel(doc, 20, 10) == Color.Red.ToArgb(), "eraser removes only the topmost stroke");
            Need(doc.Undo() && Pixel(doc, 20, 10) == Color.Blue.ToArgb(), "undo restores erased mark and z-order");
            Need(doc.Redo() && Pixel(doc, 20, 10) == Color.Red.ToArgb(), "redo restores erasure");
            Need(doc.Erase(new Point(20, 10), 0), "freehand can be erased");
            Need(Pixel(doc, 20, 10) == Color.White.ToArgb(), "eraser does not modify original raster");
        }
    }

    private static void RedactionCannotBeEditedAway()
    {
        using (var doc = Blank())
        {
            doc.Redact(new[] { new Rectangle(4, 4, 20, 20) });
            Need(!doc.Erase(new Point(4, 10), 4), "eraser cannot remove mask");
            Need(doc.HitShape(new Point(4, 10), 4) == -1, "mask cannot be selected");
            Need(doc.ShapeBounds(0).IsEmpty, "mask has no selection handles");
            Need(!doc.MoveShape(0, new Point(10, 0)) && !doc.ResizeShape(0, new Rectangle(5, 5, 2, 2)), "mask cannot move or resize");
            Need(Pixel(doc, 4, 10) == Color.Black.ToArgb(), "mask remains opaque in place");
            Need(doc.Undo() && !doc.CanUndo, "blocked actions do not push history");
            Need(Pixel(doc, 4, 10) == Color.White.ToArgb(), "undo is the way to remove a mask");
        }
    }

    private static void ShapeSelectionUsesGeometry()
    {
        using (var doc = Blank())
        {
            doc.Add(EditKind.Line, new[] { new Point(4, 4), new Point(24, 24) }, Color.Red, 2);
            doc.Add(EditKind.Rect, new[] { new Point(15, 15), new Point(30, 30) }, Color.Blue, 2);
            doc.Add(EditKind.Pen, new[] { new Point(15, 15) }, Color.Green, 4);
            Need(doc.HitShape(new Point(15, 15), 0) == 1, "selects topmost geometric shape, skipping freehand");
            Need(doc.HitShape(new Point(20, 28), 0) == 1, "rectangle can be grabbed from its interior");
            Need(doc.HitShape(new Point(4, 23), 1) == -1, "diagonal line is not hit anywhere in its bounds");
            Need(!doc.Erase(new Point(20, 28), 0), "eraser does not remove an unpainted rectangle interior");
            Need(doc.ShapeBounds(-1).IsEmpty && doc.ShapeBounds(99).IsEmpty, "invalid index has no bounds");
        }
    }

    private static void TransformsAreUndoableInCropCoordinates()
    {
        using (var doc = Blank())
        {
            doc.Add(EditKind.Rect, new[] { new Point(15, 14), new Point(35, 28) }, Color.Red, 4);
            Need(doc.Crop(new Rectangle(10, 8, 45, 38)), "crop for transforms");
            int index = doc.HitShape(new Point(5, 10), 0);
            Need(index == 0 && doc.ShapeBounds(index) == new Rectangle(5, 6, 20, 14), "selection and bounds use crop-local geometry");
            Need(doc.MoveShape(index, new Point(4, 5)), "translate by delta");
            Need(doc.ShapeBounds(index) == new Rectangle(9, 11, 20, 14), "moved bounds");
            Need(doc.ResizeShape(index, new Rectangle(10, 12, 12, 8)), "replace geometry with requested bounds");
            Need(doc.ShapeBounds(index) == new Rectangle(10, 12, 12, 8), "resized bounds");
            Need(Pixel(doc, 16, 12) == Color.Red.ToArgb() && Pixel(doc, 27, 11) == Color.White.ToArgb(), "render only resized geometry");
            Need(doc.Undo() && doc.ShapeBounds(index) == new Rectangle(9, 11, 20, 14), "undo resize");
            Need(doc.Undo() && doc.ShapeBounds(index) == new Rectangle(5, 6, 20, 14), "undo move");
            Need(!doc.MoveShape(index, Point.Empty) && !doc.ResizeShape(index, Rectangle.Empty) && doc.CanRedo, "invalid transforms preserve redo");
            Need(doc.Redo() && doc.Redo() && doc.ShapeBounds(index) == new Rectangle(10, 12, 12, 8), "redo both transforms");
        }
    }

    private static void ResizeHorizontalLine()
    {
        using (var doc = Blank())
        {
            doc.Add(EditKind.Line, new[] { new Point(30, 10), new Point(10, 10) }, Color.Blue, 3);
            Need(doc.ShapeBounds(0) == new Rectangle(10, 10, 20, 1), "horizontal line has a usable bounds box");
            Need(doc.ResizeShape(0, new Rectangle(10, 10, 30, 16)), "resize a previously collapsed axis");
            Need(doc.ShapeBounds(0) == new Rectangle(10, 10, 30, 16), "collapsed axis can expand");
            Need(Pixel(doc, 25, 18) == Color.Blue.ToArgb(), "resized line is diagonal");
        }
    }

    private static void EditBudgetPreservesExistingRedaction()
    {
        using(var bitmap=new Bitmap(24,24)) using(var doc=new EditorDocument(bitmap))
        {
            var masks=new Rectangle[4096];
            for(int i=0;i<masks.Length;i++)masks[i]=new Rectangle(4,4,2,2);
            var rejected=false;
            doc.Redact(masks);
            try{doc.Redact(new[]{new Rectangle(8,8,2,2)});}catch(InvalidOperationException){rejected=true;}
            if(!rejected)throw new Exception("expected mask budget rejection");
            using(var rendered=doc.Render())if(rendered.GetPixel(4,4).ToArgb()!=Color.Black.ToArgb()||rendered.GetPixel(8,8).ToArgb()==Color.Black.ToArgb())throw new Exception("rejected mask must preserve previous output only");
            var points=new Point[8193]; rejected=false;
            try{doc.Add(EditKind.Pen,points,Color.Red,4);}catch(InvalidOperationException){rejected=true;}
            if(!rejected)throw new Exception("expected stroke budget rejection");
        }
    }

    private static void Main()
    {
        Run(RasterOwnership);
        Run(DrawUsesOwnedPoints);
        Run(HistoryBranches);
        Run(GeometricMarksRender);
        Run(HighlighterStaysTranslucent);
        Run(HistoryIsBounded);
        Run(CropKeepsRasterAndMarksAligned);
        Run(RedactionRasterizesAtomically);
        Run(ManualRedactionIgnoresColor);
        Run(IndexedRasterCanBeEdited);
        Run(EraserRemovesTopmostStrokeOnly);
        Run(RedactionCannotBeEditedAway);
        Run(ShapeSelectionUsesGeometry);
        Run(TransformsAreUndoableInCropCoordinates);
        Run(ResizeHorizontalLine);
        Run(ShapePreviewDoesNotChangeDocument);
        Run(ShapePreviewMasksBeforeDownsampling);
        Run(RotationChangesPixelsAndHitTestingWithoutMovingCenter);
        Run(RotatedLinePreviewMatchesCroppedExport);
        Run(EditBudgetPreservesExistingRedaction);
    }
}
