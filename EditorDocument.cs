using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

internal enum EditKind { Pen, Highlighter, Rect, Ellipse, Line, Arrow, Redact, Emoji }

internal sealed class EditorDocument : IDisposable
{
    private const int HistoryLimit = 128;
    private const int MarkLimit = 512;
    private const int PointLimit = 200000;
    private const int StrokeLimit = 8192;
    private const int MaskLimit = 4096;
    private readonly Bitmap original;
    // Retained geometry is in original raster coordinates; callers work in crop-local pixels.
    private Rectangle clip;
    private readonly List<Mark> marks = new List<Mark>();
    private readonly LinkedList<Change> undo = new LinkedList<Change>();
    private readonly Stack<Change> redo = new Stack<Change>();

    // File-import budget before decoding pixels; captures use CaptureCore.ValidateCaptureArea.
    internal static void CheckImageSize(int width,int height)
    {
        if(width<=0||height<=0||width>16384||height>16384||(long)width*height>40000000)
            throw new System.IO.InvalidDataException("画像サイズの上限は各辺 16,384 px、合計 4,000 万画素です。");
    }

    internal EditorDocument(Bitmap image)
    {
        if (image == null) throw new ArgumentNullException("image");
        clip = new Rectangle(Point.Empty, image.Size);
        if (image.PixelFormat == PixelFormat.Format32bppArgb)
        {
            original = image.Clone(clip, PixelFormat.Format32bppArgb);
        }
        else
        {
            original = new Bitmap(clip.Width, clip.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var graphics = Graphics.FromImage(original))
                {
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.DrawImageUnscaled(image, 0, 0);
                }
            }
            catch
            {
                original.Dispose();
                throw;
            }
        }
    }

    internal Size Size { get { return clip.Size; } }
    internal bool CanUndo { get { return undo.Count != 0; } }
    internal bool CanRedo { get { return redo.Count != 0; } }

    internal void DrawShapePreview(Graphics g, Rectangle viewport, int index, Point delta, RectangleF? bounds,float rotation=0,bool swapCollapsedAxis=false)
    {
        if (!IsShape(index)) throw new ArgumentOutOfRangeException("index");
        var mark = marks[index];
        Mark preview;
        if (bounds.HasValue) {
            var r=bounds.Value;
            preview=mark.Resize(new RectangleF((float)r.X+clip.X,(float)r.Y+clip.Y,r.Width,r.Height),swapCollapsedAxis);
        } else preview=mark.Move(delta);
        if(rotation!=0)preview=preview.Turn(rotation);
        // Composite redactions in source space before any interpolation. Scaling
        // the unmasked original first can leak original colors around mask edges.
        using(var raster=Render(index,preview)){
            if(raster.Size==viewport.Size)g.DrawImageUnscaled(raster,viewport.Location);
            else{
                var previous=g.InterpolationMode;
                try{g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.DrawImage(raster,viewport);}
                finally{g.InterpolationMode=previous;}
            }
        }
    }

    // The canvas borrows this read-only frame on the UI thread; only the document disposes it.
    private Bitmap composite;
    internal Bitmap DisplayFrame {
        get {
            if (marks.Count == 0 && clip.Size == original.Size) return original;
            return composite ?? (composite = Render(-1,null));
        }
    }
    private void InvalidateComposite() {
        if (composite != null) { composite.Dispose(); composite = null; }
    }
    // Return an independent GDI+ image; saving, mutation and disposal belong to the consumer.
    internal Bitmap Render() { return (Bitmap)DisplayFrame.Clone(); }

    private Bitmap Render(int previewIndex,Mark preview)
    {
        var output = original.Clone(clip, PixelFormat.Format32bppArgb);
        if (marks.Count == 0) return output;
        try
        {
            using (var graphics = Graphics.FromImage(output))
            {
                graphics.TranslateTransform(-clip.X, -clip.Y);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                for(int i=0;i<marks.Count;i++){
                    var mark=i==previewIndex?preview:marks[i];
                    if (mark.Kind != EditKind.Redact) mark.Draw(graphics);
                }

                // Draw masks last with hard pixel edges; no annotation may paint over a mask.
                graphics.ResetTransform();
                graphics.SmoothingMode = SmoothingMode.None;
                graphics.CompositingMode = CompositingMode.SourceCopy;
                foreach (var mark in marks)
                    if (mark.Kind == EditKind.Redact) mark.DrawMasks(graphics, clip);
            }
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    internal void AddEmoji(int glyph)
    {
        EmojiGlyphs.Prepare(glyph);
        int size = Math.Min(64, Math.Min(clip.Width,clip.Height));
        int x=(clip.Width-size)/2,y=(clip.Height-size)/2;
        Add(EditKind.Emoji,new[]{new Point(x,y),new Point(x+size,y+size)},Color.White,1,emoji:glyph);
    }

    internal bool ShapeIsEmoji(int index) { return IsShape(index) && marks[index].Kind == EditKind.Emoji; }

    internal void Add(EditKind kind, Point[] points, Color color, float width, Color fill = default(Color), int emoji = -1)
    {
        if (kind < EditKind.Pen || kind > EditKind.Emoji || points == null || points.Length == 0 || (kind == EditKind.Emoji && emoji < 0)) return;
        if (kind == EditKind.Redact)
        {
            var a = points[0];
            var b = points[points.Length - 1];
            var rect = ClipLocal(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                (long)Math.Max(a.X, b.X) + 1, (long)Math.Max(a.Y, b.Y) + 1);
            Redact(new[] { rect });
            return;
        }
        if (!(width > 0) || float.IsInfinity(width)) return;
        if (kind != EditKind.Rect && kind != EditKind.Ellipse) fill = Color.Empty;
        if (color.A == 0 && fill.A == 0) return;
        bool freehand = kind == EditKind.Pen || kind == EditKind.Highlighter;
        int size = freehand ? points.Length : 2, total = size, count = 0;
        foreach (var mark in marks) if(mark.Kind != EditKind.Redact) { total += mark.PointCount; count++; }
        if(size > StrokeLimit || total > PointLimit || count >= MarkLimit)
            throw new InvalidOperationException("描画の上限に達しました。画像を保存するか、不要な線や図形を消してください。");
        var owned = new PointF[size];
        for (int i = 0; i < owned.Length; i++)
        {
            var p = points[freehand || i == 0 ? i : points.Length - 1];
            owned[i] = new PointF((float)p.X + clip.X, (float)p.Y + clip.Y);
        }
        if (kind == EditKind.Highlighter) color = Color.FromArgb(Math.Min(96, (int)color.A), color);
        Commit(new Change(marks.Count, null, new Mark(kind, owned, color, width, fill,emoji)));
    }

    internal bool Undo()
    {
        if (!CanUndo) return false;
        var change = undo.Last.Value;
        InvalidateComposite();
        change.Apply(this, false);
        undo.RemoveLast();
        redo.Push(change);
        return true;
    }

    internal bool Redo()
    {
        if (!CanRedo) return false;
        var change = redo.Peek();
        InvalidateComposite();
        change.Apply(this, true);
        redo.Pop();
        undo.AddLast(change);
        return true;
    }

    internal bool Crop(Rectangle area)
    {
        var next = ClipLocal(area.X, area.Y, (long)area.X + area.Width, (long)area.Y + area.Height);
        if (next.IsEmpty) return false;
        next.Offset(clip.Location);
        if (next == clip) return false;
        Commit(new Change(clip, next));
        return true;
    }

    internal bool Redact(Rectangle[] areas)
    {
        if (areas == null) return false;
        int available = MaskLimit;
        foreach (var mark in marks) available -= mark.MaskCount;
        var masks = new List<Rectangle>();
        foreach (var area in areas)
        {
            var rect = ClipLocal(area.X, area.Y, (long)area.X + area.Width, (long)area.Y + area.Height);
            if (rect.IsEmpty) continue;
            if(masks.Count >= available)
                throw new InvalidOperationException("黒塗りの上限に達しました。この操作は適用されていません。");
            rect.Offset(clip.Location);
            masks.Add(rect);
        }
        if (masks.Count == 0) return false;
        Commit(new Change(marks.Count, null, new Mark(masks.ToArray())));
        return true;
    }

    internal bool Erase(Point point, float tolerance)
    {
        int index = Hit(point, tolerance, false);
        if (index < 0) return false;
        Commit(new Change(index, marks[index], null));
        return true;
    }

    internal bool RemoveRedactions()
    {
        var changes = new List<Change>();
        for (int i = marks.Count-1; i >= 0; i--)
            if (marks[i].Kind == EditKind.Redact) changes.Add(new Change(i, marks[i], null));
        if (changes.Count == 0) return false;
        Commit(new Change(changes.ToArray()));
        return true;
    }

    internal bool HasRedactions { get { return marks.Exists(mark => mark.Kind == EditKind.Redact); } }

    internal int HitShape(Point point, float tolerance)
    {
        return Hit(point, tolerance, true);
    }

    private int Hit(Point point, float tolerance, bool shapesOnly)
    {
        if (!new Rectangle(Point.Empty, clip.Size).Contains(point) ||
            !(tolerance >= 0) || float.IsInfinity(tolerance)) return -1;
        var sourcePoint = new PointF((float)point.X + clip.X, (float)point.Y + clip.Y);
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            var mark = marks[i];
            if (mark.Kind == EditKind.Redact || (shapesOnly && !mark.IsShape)) continue;
            if (mark.Hits(sourcePoint, tolerance, shapesOnly)) return i;
        }
        return -1;
    }

    // Indices are valid for the current mark list; query again after changing the list.
    private bool IsShape(int index)
    {
        return index >= 0 && index < marks.Count && marks[index].IsShape;
    }

    internal Rectangle ShapeBounds(int index)
    {
        if (!IsShape(index)) return Rectangle.Empty;
        var bounds = marks[index].ControlBounds;
        return new Rectangle((int)bounds.Left - clip.X, (int)bounds.Top - clip.Y,
            Math.Max(1, (int)bounds.Width), Math.Max(1, (int)bounds.Height));
    }

    internal RectangleF ShapeGeometry(int index)
    {
        if (!IsShape(index)) return RectangleF.Empty;
        var bounds = marks[index].ControlBounds;
        bounds.Offset(-clip.X,-clip.Y);
        return bounds;
    }

    internal bool ShapeHasFill(int index) { return IsShape(index) && marks[index].HasFill; }
    internal bool ShapeHasOutline(int index) { return IsShape(index) && marks[index].HasOutline; }
    internal Color ShapeColor(int index,bool outline) { return outline?marks[index].Outline:marks[index].Fill; }
    internal float ShapeWidth(int index) { return marks[index].Width; }

    internal bool RestyleShape(int index, Color? stroke, float? width, Color? fill)
    {
        if (!IsShape(index)) return false;
        var current = marks[index];
        var next = current.Restyle(stroke,width,fill);
        if (next == current) return false;
        Commit(new Change(index,current,next));
        return true;
    }

    internal bool MoveShape(int index, Point delta)
    {
        if (!IsShape(index) || delta == Point.Empty) return false;
        var mark = marks[index];
        Commit(new Change(index, mark, mark.Move(delta)));
        return true;
    }

    internal float ShapeAngle(int index) { return IsShape(index)?marks[index].Angle:0; }

    internal bool RotateShape(int index,float degrees)
    {
        if(!IsShape(index)||float.IsNaN(degrees)||float.IsInfinity(degrees)||degrees%360==0)return false;
        var mark=marks[index];
        Commit(new Change(index,mark,mark.Turn(degrees)));
        return true;
    }

    internal static PointF RotatePoint(PointF point,PointF pivot,float degrees)
    {
        if(degrees==0)return point;
        double a=degrees*Math.PI/180,cs=Math.Cos(a),sn=Math.Sin(a);
        float x=point.X-pivot.X,y=point.Y-pivot.Y;
        return new PointF((float)(pivot.X+x*cs-y*sn),(float)(pivot.Y+x*sn+y*cs));
    }

    internal bool ResizeShape(int index, Rectangle bounds)
    {
        if (!IsShape(index) || bounds.Width <= 0 || bounds.Height <= 0 || bounds == ShapeBounds(index)) return false;
        var source=ShapeGeometry(index);
        return ResizeShapeGeometry(index,new RectangleF(bounds.X,bounds.Y,source.Width==0&&bounds.Width==1?0:bounds.Width,source.Height==0&&bounds.Height==1?0:bounds.Height));
    }

    internal bool ResizeShapeGeometry(int index,RectangleF bounds,bool swapCollapsedAxis=false)
    {
        if(!IsShape(index)||bounds.Width<0||bounds.Height<0||(bounds.Width==0&&bounds.Height==0)||bounds==ShapeGeometry(index))return false;
        var mark=marks[index];bounds.Offset(clip.X,clip.Y);
        Commit(new Change(index,mark,mark.Resize(bounds,swapCollapsedAxis)));
        return true;
    }

    private Rectangle ClipLocal(int left, int top, long right, long bottom)
    {
        left = Math.Max(left, 0);
        top = Math.Max(top, 0);
        right = Math.Min(right, clip.Width);
        bottom = Math.Min(bottom, clip.Height);
        return right > left && bottom > top ? Rectangle.FromLTRB(left, top, (int)right, (int)bottom) : Rectangle.Empty;
    }

    private void Commit(Change change)
    {
        InvalidateComposite();
        change.Apply(this, true);
        redo.Clear();
        undo.AddLast(change);
        if (undo.Count > HistoryLimit) undo.RemoveFirst();
    }

    public void Dispose()
    {
        InvalidateComposite();
        original.Dispose();
        marks.Clear();
        undo.Clear();
        redo.Clear();
    }

    // History stores only the affected mark or clip rectangle, never raster snapshots.
    private sealed class Change
    {
        private readonly int index;
        private readonly Mark before, after;
        private readonly Rectangle beforeClip, afterClip;
        private readonly Change[] batch;

        internal Change(Change[] batch) { this.batch = batch; }

        internal Change(Rectangle beforeClip, Rectangle afterClip)
        {
            index = -1;
            this.beforeClip = beforeClip;
            this.afterClip = afterClip;
        }

        internal Change(int index, Mark before, Mark after)
        {
            this.index = index;
            this.before = before;
            this.after = after;
        }

        internal void Apply(EditorDocument document, bool forward)
        {
            if (batch != null)
            {
                for (int i = 0; i < batch.Length; i++) batch[forward ? i : batch.Length-1-i].Apply(document, forward);
                return;
            }
            if (index == -1)
            {
                document.clip = forward ? afterClip : beforeClip;
                return;
            }
            var source = forward ? before : after;
            var destination = forward ? after : before;
            if (source == null) document.marks.Insert(index, destination);
            else if (destination == null) document.marks.RemoveAt(index);
            else document.marks[index] = destination;
        }
    }

    private sealed class Mark
    {
        internal readonly EditKind Kind;
        private readonly PointF[] points;
        private readonly Rectangle[] masks;
        internal int PointCount { get { return points == null ? 0 : points.Length; } }
        internal int MaskCount { get { return masks == null ? 0 : masks.Length; } }
        private readonly Color color;
        private readonly float width;

        private readonly Color fill;
        private readonly int emoji;
        internal readonly float Angle;

        internal Mark(EditKind kind, PointF[] owned, Color color, float width, Color fill, int emoji = -1,float angle=0)
        {
            Kind = kind;
            points = owned;
            this.color = color;
            this.width = width;
            this.fill = fill;
            this.emoji = emoji;
            Angle=angle;
        }

        internal Mark(Rectangle[] ownedMasks)
        {
            Kind = EditKind.Redact;
            masks = ownedMasks;
        }

        internal bool IsShape { get { return (Kind >= EditKind.Rect && Kind <= EditKind.Arrow) || Kind == EditKind.Emoji; } }
        internal bool HasFill { get { return fill.A != 0; } }
        internal bool HasOutline { get { return color.A != 0; } }
        internal Color Outline { get { return color; } }
        internal Color Fill { get { return fill; } }
        internal float Width { get { return width; } }

        // Handles describe the drag geometry, excluding stroke thickness and the arrow decoration.
        internal RectangleF ControlBounds
        {
            get
            {
                var a = points[0];
                var b = points[points.Length - 1];
                return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            }
        }

        internal Mark Restyle(Color? stroke, float? thickness, Color? background)
        {
            if (Kind == EditKind.Emoji) return this;
            var newStroke = stroke ?? color;
            float newWidth = thickness ?? width;
            var newFill = Kind == EditKind.Rect || Kind == EditKind.Ellipse ? background ?? fill : Color.Empty;
            if (!(newWidth > 0) || float.IsInfinity(newWidth) || (newStroke.A == 0 && newFill.A == 0)) return this;
            if (newStroke.ToArgb() == color.ToArgb() && newWidth == width && newFill.ToArgb() == fill.ToArgb()) return this;
            // Marks own immutable geometry; history can share it across style-only changes.
            return new Mark(Kind,points,newStroke,newWidth,newFill,emoji,Angle);
        }

        internal Mark Move(Point delta)
        {
            var a = points[0];
            var b = points[1];
            return WithEndpoints(new PointF(a.X + delta.X, a.Y + delta.Y), new PointF(b.X + delta.X, b.Y + delta.Y));
        }

        internal Mark Resize(RectangleF target,bool swapCollapsedAxis)
        {
            var a = points[0];
            var b = points[1];
            // Preserve endpoint orientation, even if one axis was collapsed before this resize.
            bool aLeft = a.X < b.X || (a.X == b.X && a.Y <= b.Y);
            bool aTop = a.Y < b.Y || (a.Y == b.Y && a.X <= b.X);
            if(swapCollapsedAxis){if(a.X==b.X)aLeft=!aLeft;if(a.Y==b.Y)aTop=!aTop;}
            float right=target.Right,bottom=target.Bottom;
            return WithEndpoints(new PointF(aLeft ? target.Left : right, aTop ? target.Top : bottom),
                new PointF(aLeft ? right : target.Left, aTop ? bottom : target.Top));
        }

        private Mark WithEndpoints(PointF first, PointF last)
        {
            return new Mark(Kind, new[] { first, last }, color, width, fill, emoji,Angle);
        }

        internal Mark Turn(float delta){return new Mark(Kind,points,color,width,fill,emoji,(Angle+delta)%360);}
        private PointF Center { get { var r=ControlBounds; return new PointF(r.X+r.Width/2,r.Y+r.Height/2); } }

        internal bool Hits(PointF point, float tolerance, bool includeInterior)
        {
            if(Angle!=0)point=RotatePoint(point,Center,-Angle);
            if (Kind == EditKind.Emoji) return RectangleF.Inflate(ControlBounds,tolerance,tolerance).Contains(point);
            float strokeWidth = (float)Math.Min(float.MaxValue, width + 2 * (double)tolerance);
            using (var path = new GraphicsPath())
            {
                BuildPath(path);
                if (path.PointCount == 0)
                {
                    double dx = (double)point.X - points[0].X, dy = (double)point.Y - points[0].Y;
                    double radius = strokeWidth / 2.0;
                    return dx * dx + dy * dy <= radius * radius;
                }
                if ((includeInterior || fill.A != 0) && (Kind == EditKind.Rect || Kind == EditKind.Ellipse) && path.IsVisible(point)) return true;
                if (color.A != 0) using (var pen = Stroke(strokeWidth)) return path.IsOutlineVisible(point, pen);
                return false;
            }
        }

        internal void DrawMasks(Graphics graphics, Rectangle clip)
        {
            foreach (var mask in masks)
            {
                var visible = Rectangle.Intersect(mask, clip);
                if (visible.Width <= 0 || visible.Height <= 0) continue;
                visible.Offset(-clip.X, -clip.Y);
                graphics.FillRectangle(Brushes.Black, visible);
            }
        }

        internal void Draw(Graphics graphics)
        {
            if(Angle==0){DrawLocal(graphics);return;}
            var state=graphics.Save();
            try{using(var transform=new Matrix()){transform.RotateAt(Angle,Center);graphics.MultiplyTransform(transform,MatrixOrder.Prepend);} DrawLocal(graphics);}
            finally{graphics.Restore(state);}
        }

        private void DrawLocal(Graphics graphics)
        {
            if (Kind == EditKind.Emoji) { EmojiGlyphs.Draw(graphics,emoji,ControlBounds); return; }
            using (var path = new GraphicsPath())
            {
                BuildPath(path);
                if (path.PointCount == 0)
                {
                    using (var brush = new SolidBrush(color))
                        graphics.FillEllipse(brush, points[0].X - width / 2, points[0].Y - width / 2, width, width);
                }
                else
                {
                    if (fill.A != 0) using (var brush = new SolidBrush(fill)) graphics.FillPath(brush, path);
                    if (color.A != 0) using (var pen = Stroke(width)) graphics.DrawPath(pen, path);
                }
            }
        }

        private Pen Stroke(float strokeWidth)
        {
            return new Pen(color, strokeWidth)
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            };
        }

        private void BuildPath(GraphicsPath path)
        {
            var a = points[0];
            var b = points[points.Length - 1];
            if (Kind == EditKind.Rect || Kind == EditKind.Ellipse)
            {
                var bounds = ControlBounds;
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    if (Kind == EditKind.Rect) path.AddRectangle(bounds);
                    else path.AddEllipse(bounds);
                    return;
                }
            }
            // An all-identical path is drawn and hit-tested as a round dot instead.
            int distinct = 1;
            while (distinct < points.Length && points[distinct] == a) distinct++;
            if (distinct == points.Length) return;
            path.AddLines(points);
            if (Kind == EditKind.Arrow)
            {
                double dx = (double)b.X - a.X, dy = (double)b.Y - a.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                double head = Math.Min(length, Math.Max(8, 3 * (double)width));
                float ux = (float)(head * dx / length), uy = (float)(head * dy / length);
                path.StartFigure();
                path.AddLines(new[] {
                    new PointF(b.X - ux - uy / 2, b.Y - uy + ux / 2), b,
                    new PointF(b.X - ux + uy / 2, b.Y - uy - ux / 2)
                });
            }
        }
    }
}
