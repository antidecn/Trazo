using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Trazo {

    /// <summary>
    /// Elemento dibujado sobre la captura. Se guarda como vector para poder moverlo,
    /// recolorearlo o borrarlo antes de exportar.
    /// </summary>
    internal abstract class Shape {

        /// <summary>Distancia en píxeles a la que se considera que el ratón está "sobre" un trazo.</summary>
        private const float HitTolerance = 7;
        /// <summary>La misma distancia para arrastrar lo ya seleccionado: más holgada, porque no hay duda de a qué se apunta.</summary>
        private const float GrabTolerance = 14;

        public Color Stroke { get; set; } = Color.Red;
        public Color? Fill { get; set; }
        public float Width { get; set; } = 3;

        public abstract void Draw(Graphics g);
        public abstract Rectangle Bounds { get; }
        public bool HitTest(Point p) => HitTest(p, HitTolerance);
        /// <summary>Si, estando seleccionado, se puede arrastrar desde ese punto.</summary>
        public virtual bool CanGrab(Point p) => HitTest(p, GrabTolerance);
        protected abstract bool HitTest(Point p, float tolerance);
        public abstract void Offset(int dx, int dy);

        /// <summary>Se ha quedado tan pequeño (al dibujarlo o al redimensionarlo) que no se conserva.</summary>
        public virtual bool TooSmall => false;

        /// <summary>Termina de dibujarse: suelta lo que solo hacía falta mientras se pintaba.</summary>
        public virtual void Finish() { }

        public Shape Clone() => (Shape)MemberwiseClone();

        /// <summary>Si el punto cae sobre el trazo de <paramref name="path"/> (de ese grosor), con margen para acertar con el ratón.</summary>
        protected static bool OnOutline(GraphicsPath path, Point p, float strokeWidth, float tolerance) {
            using var pen = new Pen(Color.Black, strokeWidth + tolerance * 2);
            return path.IsOutlineVisible(p, pen);
        }

        protected Pen CreatePen() => new(Stroke, Width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };

        protected Rectangle Padded(Rectangle r) {
            int pad = (int)Math.Ceiling(Width) + 2;
            r.Inflate(pad, pad);
            return r;
        }

        protected float HeadLength => Math.Max(12, Width * 4);

        /// <summary>
        /// Triángulo de la punta de una flecha que llega a <paramref name="tip"/> desde <paramref name="from"/>;
        /// null si los dos puntos coinciden. <paramref name="length"/> es lo que mide la punta: el trazo debe
        /// acabar ahí para que no asome por delante. La punta no pasa de <paramref name="room"/>, lo que mide
        /// la flecha entera (en una flecha de varios tramos puede ser más larga que el último).
        /// </summary>
        protected PointF[]? ArrowHead(PointF from, PointF tip, float room, out float length) {
            float dx = tip.X - from.X, dy = tip.Y - from.Y;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            length = Math.Min(HeadLength, room);
            if (len < 1) return null;

            float ux = dx / len, uy = dy / len;
            float halfWidth = length * 0.55f;
            var baseCenter = new PointF(tip.X - ux * length, tip.Y - uy * length);
            return new[] {
                tip,
                new PointF(baseCenter.X - uy * halfWidth, baseCenter.Y + ux * halfWidth),
                new PointF(baseCenter.X + uy * halfWidth, baseCenter.Y - ux * halfWidth),
            };
        }

        protected void FillArrowHead(Graphics g, PointF[] head) {
            using var brush = new SolidBrush(Stroke);
            g.FillPolygon(brush, head);
        }
    }

    /// <summary>Figura definida por dos puntos: las esquinas de un rectángulo o elipse, o los extremos de una flecha o línea.</summary>
    internal abstract class TwoPointShape : Shape {

        public Point Start { get; set; }
        public Point End { get; set; }

        public override void Offset(int dx, int dy) {
            Start = new Point(Start.X + dx, Start.Y + dy);
            End = new Point(End.X + dx, End.Y + dy);
        }
    }

    /// <summary>Figura definida por dos esquinas (rectángulo, elipse).</summary>
    internal abstract class BoxShape : TwoPointShape {

        public Rectangle Rect => MathUtil.Normalize(Start, End);
        public override Rectangle Bounds => Padded(Rect);

        public override bool TooSmall => Rect.Width < 3 || Rect.Height < 3;

        protected abstract void AddToPath(GraphicsPath path, Rectangle r);

        public override void Draw(Graphics g) {
            Rectangle r = Rect;
            if (r.Width < 1 || r.Height < 1) return;
            using var path = new GraphicsPath();
            AddToPath(path, r);
            if (Fill is Color fill) {
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, path);
            }
            using var pen = CreatePen();
            g.DrawPath(pen, path);
        }

        protected override bool HitTest(Point p, float tolerance) {
            Rectangle r = Rect;
            if (r.Width < 1 || r.Height < 1) return false;
            using var path = new GraphicsPath();
            AddToPath(path, r);
            return Fill != null && path.IsVisible(p) || OnOutline(path, p, Width, tolerance);
        }

        /// <summary>También desde dentro, aunque no tenga relleno.</summary>
        public override bool CanGrab(Point p) => Contains(p) || base.CanGrab(p);

        public bool Contains(Point p) => Rect.Contains(p);
    }

    internal sealed class RectangleShape : BoxShape {
        protected override void AddToPath(GraphicsPath path, Rectangle r) => path.AddRectangle(r);
    }

    internal sealed class EllipseShape : BoxShape {
        protected override void AddToPath(GraphicsPath path, Rectangle r) => path.AddEllipse(r);
    }

    /// <summary>Figura definida por dos extremos (flecha, línea).</summary>
    internal abstract class SegmentShape : TwoPointShape {

        public override Rectangle Bounds => Padded(MathUtil.Normalize(Start, End));

        public override bool TooSmall => MathUtil.Distance(Start, End) < 5;

        protected override bool HitTest(Point p, float tolerance) {
            using var path = new GraphicsPath();
            path.AddLine(Start, End);
            return OnOutline(path, p, Width, tolerance);
        }
    }

    /// <summary>Figura definida por un recorrido de varios puntos (flecha pintada, subrayado).</summary>
    internal abstract class PolylineShape : Shape {

        /// <summary>Puntos del recorrido, del principio al final.</summary>
        public Point[] Points { get; protected set; } = Array.Empty<Point>();

        protected float TotalLength => (float)MathUtil.PathLength(Points);

        public override void Offset(int dx, int dy) {
            // Copia nueva: las copias para deshacer comparten la anterior
            Points = Points.Select(p => new Point(p.X + dx, p.Y + dy)).ToArray();
        }
    }

    internal sealed class LineShape : SegmentShape {
        public override void Draw(Graphics g) {
            if (Start == End) return;
            using var pen = CreatePen();
            g.DrawLine(pen, Start, End);
        }
    }

    /// <summary>
    /// Trazo de rotulador fluorescente. Tiñe la captura original multiplicando su color, como la tinta de un
    /// subrayador: lo claro toma el color y el texto oscuro sigue nítido. Se pinta debajo del resto de elementos
    /// (también del pixelado, para no destapar lo que oculta). Se pinta a mano alzada, o recto con Mayús.
    /// </summary>
    internal sealed class HighlighterShape : PolylineShape {

        /// <summary>Colores del desplegable; el usuario puede añadir uno propio.</summary>
        public static readonly Color[] Pastels = {
            Color.FromArgb(255, 236, 130),   // amarillo
            Color.FromArgb(180, 236, 160),   // verde
            Color.FromArgb(255, 190, 220),   // rosa
            Color.FromArgb(170, 215, 255),   // azul
        };

        /// <summary>Lo ancho que es el trazo respecto al grosor elegido: el de una línea de texto.</summary>
        private const float ThicknessFactor = 6;

        public HighlighterShape(Bitmap source, Point start) {
            this.source = source;
            trace = new List<Point> { start };
            Points = new[] { start, start };
        }

        private readonly Bitmap source;

        public Point Start => Points[0];

        // Todo lo pintado a mano mientras se pinta: con Mayús se muestra recto, pero al soltarla vuelve el trazo a mano
        private List<Point>? trace;

        /// <summary>Añade un punto al trazo; con <paramref name="straightEnd"/>, el trazo es recto del origen a ese punto.</summary>
        public void AddPoint(Point p, Point? straightEnd) {
            if (trace == null) return;
            // Los puntos casi repetidos no aportan nada al trazo
            if (MathUtil.Distance(p, trace[trace.Count - 1]) >= 2) trace.Add(p);
            Points = straightEnd is Point end ? new[] { trace[0], end } : trace.ToArray();
        }

        /// <summary>Termina de pintar: el trazo a mano ya no hace falta.</summary>
        public override void Finish() => trace = null;

        public override bool TooSmall => TotalLength < 5;

        private float Thickness => Width * ThicknessFactor;

        private Pen CreateMarker() => new(Color.Black, Thickness) {
            StartCap = LineCap.Square, EndCap = LineCap.Square, LineJoin = LineJoin.Round,
        };

        private GraphicsPath CreateLine() {
            var path = new GraphicsPath();
            path.AddLines(Points);
            return path;
        }

        public override Rectangle Bounds {
            get {
                Rectangle r = MathUtil.BoundingBox(Points);
                // Las puntas cuadradas sobresalen medio grosor por cada extremo (más en diagonal)
                int pad = (int)Math.Ceiling(Thickness * 0.75f) + 2;
                r.Inflate(pad, pad);
                return r;
            }
        }

        protected override bool HitTest(Point p, float tolerance) {
            using GraphicsPath path = CreateLine();
            return OnOutline(path, p, Thickness, tolerance);
        }

        public override void Draw(Graphics g) {
            if (TooSmall) return;
            using GraphicsPath path = CreateLine();
            using (Pen marker = CreateMarker()) path.Widen(marker);
            // Donde el trazo se cruza consigo mismo también se rellena (con el modo por defecto quedarían huecos)
            path.FillMode = FillMode.Winding;

            Rectangle r = Rectangle.Intersect(Rectangle.Ceiling(path.GetBounds()), new Rectangle(Point.Empty, source.Size));
            if (r.Width < 1 || r.Height < 1) return;
            // Cada canal de la captura multiplicado por el del color
            using var attrs = new ImageAttributes();
            attrs.SetColorMatrix(new ColorMatrix(new[] {
                new[] { Stroke.R / 255f, 0, 0, 0, 0 },
                new[] { 0, Stroke.G / 255f, 0, 0, 0 },
                new[] { 0, 0, Stroke.B / 255f, 0, 0 },
                new[] { 0f, 0, 0, 1, 0 },
                new[] { 0f, 0, 0, 0, 1 },
            }));
            using var brush = new TextureBrush(source, r, attrs);
            brush.TranslateTransform(r.X, r.Y);
            g.FillPath(brush, path);
        }
    }

    internal sealed class ArrowShape : SegmentShape {

        public override Rectangle Bounds {
            get {
                Rectangle r = MathUtil.Normalize(Start, End);
                int pad = (int)Math.Ceiling(HeadLength);
                r.Inflate(pad, pad);
                return r;
            }
        }

        public override void Draw(Graphics g) {
            PointF[]? head = ArrowHead(Start, End, (float)MathUtil.Distance(Start, End), out _);
            if (head == null) return;
            // Hasta el centro de la base de la punta
            var baseCenter = new PointF((head[1].X + head[2].X) / 2, (head[1].Y + head[2].Y) / 2);
            using (var pen = CreatePen()) {
                g.DrawLine(pen, Start, baseCenter);
            }
            FillArrowHead(g, head);
        }
    }

    /// <summary>
    /// Flecha pintada a mano: el recorrido se endereza en tramos rectos (horizontales y verticales
    /// si se acercan a ellos) unidos en ángulo recto o con esquinas redondeadas.
    /// </summary>
    internal sealed class PathArrowShape : PolylineShape {

        // Points: vértices del recorrido ya enderezado, del origen a la punta
        public bool Rounded { get; set; }

        // Mientras se pinta (se descarta al terminar): el trazo a mano, que no se muestra y solo sirve para calcular
        // el recorrido; el origen y las esquinas ya fijadas; y desde qué punto del trazo se calcula el resto
        private List<Point>? trace;
        private List<Point>? settled;
        private int settledFrom;

        public PathArrowShape(Point start) {
            trace = new List<Point> { start };
            settled = new List<Point> { start };
            Points = new[] { start, start };
        }

        private float CornerRadius => 14 + Width * 3;

        /// <summary>
        /// Añade un punto al trazo y recalcula el recorrido. Solo se recalcula lo que va desde la última esquina fijada:
        /// una esquina se fija cuando el trazo ya ha girado otra vez más allá, para que la flecha no cambie de forma
        /// de golpe en lo ya dibujado.
        /// </summary>
        public void AddPoint(Point p, bool axisOnly) {
            if (trace == null || settled == null) return;
            trace.Add(p);

            Point corner = settled[settled.Count - 1];
            int fixedCorners = settled.Count - 1;
            var rest = new List<Point> { corner };
            rest.AddRange(trace.Skip(settledFrom + 1));
            double eps = PathRouter.Tolerance(trace);
            // Tras una esquina fijada, todo horizontal o vertical: una diagonal solo vale como flecha de un tramo
            Point[] route = PathRouter.Route(rest, axisOnly || fixedCorners > 0, PathRouter.MaxCorners - fixedCorners, eps);

            var pts = settled.Take(fixedCorners).Concat(route).ToList();
            PathRouter.Clean(pts);
            Points = pts.Count >= 2 ? pts.ToArray() : new[] { corner, p };

            // Con dos esquinas o más y el último tramo bien encaminado, la primera ya no va a cambiar
            if (route.Length >= 4 && MathUtil.Distance(route[route.Length - 2], route[route.Length - 1]) >= eps * 3) {
                settled.Add(route[1]);
                settledFrom = NearestIndex(trace, route[1], settledFrom);
            }
        }

        private static int NearestIndex(List<Point> pts, Point target, int from) {
            int best = from;
            double min = double.MaxValue;
            for (int i = from; i < pts.Count; i++) {
                double d = MathUtil.Distance(pts[i], target);
                if (d < min) { min = d; best = i; }
            }
            return best;
        }

        /// <summary>Termina de pintar: el trazo a mano ya no hace falta.</summary>
        public override void Finish() {
            trace = null;
            settled = null;
        }

        // Edición de un punto clave: recorrido al empezar a arrastrar y qué tramos eran horizontales o verticales
        private Point[]? editOrigin;
        private bool[]? editHorizontal, editVertical;

        public void BeginEdit() {
            editOrigin = Points;
            int segments = Points.Length - 1;
            editHorizontal = new bool[segments];
            editVertical = new bool[segments];
            for (int k = 0; k < segments; k++) {
                Point a = Points[k], b = Points[k + 1];
                editHorizontal[k] = a.Y == b.Y && a.X != b.X;
                editVertical[k] = a.X == b.X && a.Y != b.Y;
            }
        }

        /// <summary>
        /// Lleva el punto clave <paramref name="index"/> a <paramref name="p"/>. Los tramos horizontales y verticales
        /// que salen de él lo siguen siendo: el punto vecino se desplaza con él (como al mover un tramo entero).
        /// </summary>
        public void MoveVertex(int index, Point p) {
            if (editOrigin == null || editHorizontal == null || editVertical == null) return;
            // Copia nueva: las copias para deshacer comparten la anterior
            var pts = (Point[])editOrigin.Clone();
            pts[index] = p;
            if (index > 0) {
                if (editHorizontal[index - 1]) pts[index - 1].Y = p.Y;
                else if (editVertical[index - 1]) pts[index - 1].X = p.X;
            }
            if (index < pts.Length - 1) {
                if (editHorizontal[index]) pts[index + 1].Y = p.Y;
                else if (editVertical[index]) pts[index + 1].X = p.X;
            }
            Points = pts;
        }

        /// <summary>Termina de arrastrar: se quitan los puntos que hayan quedado repetidos o en medio de un tramo.</summary>
        public void EndEdit() {
            editOrigin = null;
            editHorizontal = editVertical = null;
            var pts = Points.ToList();
            PathRouter.Clean(pts);
            if (pts.Count >= 2) Points = pts.ToArray();
        }

        public override bool TooSmall => TotalLength < 8;

        public override Rectangle Bounds {
            get {
                Rectangle r = MathUtil.BoundingBox(Points);
                int pad = (int)Math.Ceiling(Math.Max(HeadLength, Width)) + 2;
                r.Inflate(pad, pad);
                return r;
            }
        }

        protected override bool HitTest(Point p, float tolerance) {
            using GraphicsPath path = BuildPath(0);
            return path.PointCount >= 2 && OnOutline(path, p, Width, tolerance);
        }

        public override void Draw(Graphics g) {
            // Aunque el último tramo sea corto, la punta mantiene su tamaño
            PointF[]? head = ArrowHead(Points[Points.Length - 2], Points[Points.Length - 1], TotalLength, out float length);
            if (head == null) return;
            using (GraphicsPath path = BuildPath(length))
            using (Pen pen = CreatePen()) {
                if (!Rounded) pen.LineJoin = LineJoin.Miter;
                g.DrawPath(pen, path);
            }
            FillArrowHead(g, head);
        }

        /// <summary>Recorrido con las esquinas redondeadas si toca, recortado <paramref name="trimEnd"/> px antes de la punta.</summary>
        private GraphicsPath BuildPath(float trimEnd) {
            var pts = Points.Select(p => (PointF)p).ToList();
            int n = pts.Count;
            if (trimEnd > 0) {
                PointF a = pts[n - 2], b = pts[n - 1];
                float len = Length(a, b);
                if (len > 0) pts[n - 1] = Lerp(b, a, Math.Min(trimEnd, len) / len);
            }

            var path = new GraphicsPath();
            if (!Rounded || n < 3) {
                path.AddLines(pts.ToArray());
                return path;
            }

            PointF current = pts[0];
            for (int i = 1; i < n - 1; i++) {
                PointF prev = pts[i - 1], corner = pts[i], next = pts[i + 1];
                float lenIn = Length(prev, corner), lenOut = Length(corner, next);
                if (lenIn < 0.5f || lenOut < 0.5f) continue;

                // Ángulo que gira el recorrido en la esquina
                double inX = (corner.X - prev.X) / lenIn, inY = (corner.Y - prev.Y) / lenIn;
                double outX = (next.X - corner.X) / lenOut, outY = (next.Y - corner.Y) / lenOut;
                double turn = Math.Acos(Math.Max(-1, Math.Min(1, inX * outX + inY * outY)));
                if (turn < 0.01 || turn > Math.PI - 0.01) continue;

                // Los tramos interiores se reparten entre sus dos esquinas; el primero y el último, enteros
                float maxIn = i == 1 ? lenIn : lenIn / 2, maxOut = i == n - 2 ? lenOut : lenOut / 2;
                double tan = Math.Tan(turn / 2);
                float t = (float)Math.Min(CornerRadius * tan, Math.Min(maxIn, maxOut));
                PointF t1 = Lerp(corner, prev, t / lenIn), t2 = Lerp(corner, next, t / lenOut);
                // Curva de Bézier que aproxima un arco de circunferencia
                float k = (float)(4.0 / 3.0 * Math.Tan(turn / 4) / tan);
                path.AddLine(current, t1);
                path.AddBezier(t1, Lerp(t1, corner, k), Lerp(t2, corner, k), t2);
                current = t2;
            }
            path.AddLine(current, pts[n - 1]);
            return path;
        }

        private static float Length(PointF a, PointF b) => (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        private static PointF Lerp(PointF a, PointF b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    }

    /// <summary>Convierte un trazo a mano en unos pocos tramos rectos.</summary>
    internal static class PathRouter {

        /// <summary>Un tramo a menos de estos grados de la horizontal o la vertical se endereza a ella.</summary>
        private const double SnapDegrees = 20;

        /// <summary>Esquinas como máximo, para que la flecha siga siendo sencilla.</summary>
        public const int MaxCorners = 4;

        /// <summary>Lo más que puede girar el recorrido en una esquina, con margen sobre el ángulo recto.</summary>
        private const double MaxTurnDegrees = 115;

        /// <summary>Lo más que puede girar en total en un mismo sentido: media vuelta (forma de U), con margen.</summary>
        private const double MaxTotalTurnDegrees = 200;

        private enum Dir { H, V, Diagonal }

        /// <summary>
        /// Cuánto puede separarse el trazo de un tramo recto sin que cuente como esquina. Crece con el tamaño
        /// del trazo: un temblor en un trazo grande no es una esquina.
        /// </summary>
        public static double Tolerance(IReadOnlyList<Point> pts) {
            double diag = MathUtil.Distance(new Point(pts.Min(p => p.X), pts.Min(p => p.Y)), new Point(pts.Max(p => p.X), pts.Max(p => p.Y)));
            return Math.Max(6, Math.Min(28, diag * 0.06));
        }

        /// <param name="axisOnly">Todos los tramos horizontales o verticales, sin diagonales.</param>
        /// <param name="maxCorners">Esquinas como máximo (menos si parte de la flecha ya está fijada).</param>
        /// <param name="eps">Tolerancia de <see cref="Tolerance"/>, calculada sobre el trazo entero.</param>
        public static Point[] Route(IReadOnlyList<Point> raw, bool axisOnly, int maxCorners, double eps) {
            Point start = raw[0], end = raw[raw.Count - 1];
            var pts = new List<Point> { start };
            foreach (Point p in raw.Skip(1)) {
                if (MathUtil.Distance(p, pts[pts.Count - 1]) >= 2) pts.Add(p);
            }
            if (pts[pts.Count - 1] != end) pts.Add(end);
            if (pts.Count < 2) return new[] { start, end };

            List<Point> v = Simplify(pts, eps);
            RemoveShortSegments(v, eps * 1.5);

            List<Dir> dirs = Reduce(v, axisOnly, maxCorners, eps);

            // Las diagonales solo valen como flecha de un solo tramo. Si el recorrido tiene esquinas, una diagonal
            // suele ser un desliz del ratón: si casi todo es esa diagonal, queda una diagonal de origen a punta;
            // si no, cada diagonal se endereza al eje más cercano y se une con el tramo de al lado.
            if (dirs.Count > 1 && dirs.Contains(Dir.Diagonal)) {
                double total = 0, longestDiagonal = 0;
                for (int k = 0; k < dirs.Count; k++) {
                    double length = MathUtil.Distance(v[k], v[k + 1]);
                    total += length;
                    if (dirs[k] == Dir.Diagonal) longestDiagonal = Math.Max(longestDiagonal, length);
                }
                if (longestDiagonal >= total * 0.75) {
                    v = new List<Point> { start, end };
                    dirs = Classify(v, axisOnly);
                } else {
                    dirs = Reduce(v, axisOnly: true, maxCorners, eps);
                }
            }

            // Coordenada fija de cada tramo recto: Y en los horizontales, X en los verticales.
            // El primero pasa por el origen y el último por la punta; los demás, por su punto medio.
            int last = dirs.Count - 1;
            var fixedCoord = new int[dirs.Count];
            for (int k = 0; k <= last; k++) {
                Point a = v[k], b = v[k + 1];
                fixedCoord[k] = dirs[k] switch {
                    Dir.H => k == 0 ? a.Y : k == last ? b.Y : (a.Y + b.Y) / 2,
                    Dir.V => k == 0 ? a.X : k == last ? b.X : (a.X + b.X) / 2,
                    _ => 0,
                };
            }

            var result = new List<Point>();
            for (int j = 0; j < v.Count; j++) {
                int x = v[j].X, y = v[j].Y;
                foreach (int k in new[] { j - 1, j }) {
                    if (k < 0 || k > last) continue;
                    if (dirs[k] == Dir.H) y = fixedCoord[k];
                    else if (dirs[k] == Dir.V) x = fixedCoord[k];
                }
                var p = new Point(x, y);
                if (result.Count == 0 || result[result.Count - 1] != p) result.Add(p);
            }
            RemoveCollinear(result);
            if (result.Count < 2) return new[] { start, end };
            return result.ToArray();
        }

        /// <summary>
        /// Clasifica los tramos, une los consecutivos que van en la misma dirección y limita la forma:
        /// como mucho <paramref name="maxCorners"/> esquinas, ninguna que gire más de un ángulo recto y no más de media vuelta
        /// en total en un mismo sentido (nada de bucles ni círculos).
        /// </summary>
        private static List<Dir> Reduce(List<Point> v, bool axisOnly, int maxCorners, double eps) {
            while (true) {
                List<Dir> dirs = Classify(v, axisOnly);
                if (MergeOnce(v, dirs, eps)) continue;
                if (RemoveSharpTurn(v)) continue;
                if (v.Count > maxCorners + 2) {
                    RemoveLeastSignificant(v);
                    continue;
                }
                return dirs;
            }
        }

        /// <summary>Ramer–Douglas–Peucker: se queda con los puntos que se separan más de <paramref name="eps"/> de la recta.</summary>
        private static List<Point> Simplify(List<Point> pts, double eps) {
            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, pts.Count - 1));
            while (stack.Count > 0) {
                (int a, int b) = stack.Pop();
                double max = 0;
                int index = -1;
                for (int i = a + 1; i < b; i++) {
                    double d = DistanceToSegment(pts[i], pts[a], pts[b]);
                    if (d > max) { max = d; index = i; }
                }
                if (index < 0 || max <= eps) continue;
                keep[index] = true;
                stack.Push((a, index));
                stack.Push((index, b));
            }
            return pts.Where((_, i) => keep[i]).ToList();
        }

        private static double DistanceToSegment(Point p, Point a, Point b) {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            if (len2 == 0) return MathUtil.Distance(p, a);
            double t = Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2));
            double px = a.X + t * dx - p.X, py = a.Y + t * dy - p.Y;
            return Math.Sqrt(px * px + py * py);
        }

        /// <summary>Quita los tramos muy cortos (titubeos al empezar, al terminar o en las esquinas).</summary>
        private static void RemoveShortSegments(List<Point> v, double minLength) {
            bool changed = true;
            while (changed && v.Count > 2) {
                changed = false;
                for (int i = 0; i < v.Count - 1 && v.Count > 2; i++) {
                    if (MathUtil.Distance(v[i], v[i + 1]) >= minLength) continue;
                    if (i == 0) v.RemoveAt(1);
                    else if (i + 1 == v.Count - 1) v.RemoveAt(i);
                    else {
                        v[i] = new Point((v[i].X + v[i + 1].X) / 2, (v[i].Y + v[i + 1].Y) / 2);
                        v.RemoveAt(i + 1);
                    }
                    changed = true;
                    break;
                }
            }
        }

        private static List<Dir> Classify(List<Point> v, bool axisOnly) {
            var dirs = new List<Dir>();
            for (int i = 0; i < v.Count - 1; i++) {
                int dx = Math.Abs(v[i + 1].X - v[i].X), dy = Math.Abs(v[i + 1].Y - v[i].Y);
                double angle = Math.Atan2(Math.Min(dx, dy), Math.Max(dx, dy)) * 180 / Math.PI;
                dirs.Add(axisOnly || angle <= SnapDegrees ? (dx >= dy ? Dir.H : Dir.V) : Dir.Diagonal);
            }
            return dirs;
        }

        /// <summary>
        /// Une dos tramos consecutivos en la misma dirección, o deja en una sola esquina una diagonal corta
        /// entre un tramo horizontal y uno vertical (lo que queda de una esquina dibujada en curva).
        /// </summary>
        private static bool MergeOnce(List<Point> v, List<Dir> dirs, double eps) {
            for (int i = 0; i < dirs.Count - 1; i++) {
                bool same = dirs[i] != Dir.Diagonal && dirs[i] == dirs[i + 1]
                    || dirs[i] == Dir.Diagonal && dirs[i + 1] == Dir.Diagonal && AngleBetween(v[i], v[i + 1], v[i + 2]) < 15;
                if (same) {
                    v.RemoveAt(i + 1);
                    return true;
                }
            }
            for (int i = 1; i < dirs.Count - 1; i++) {
                if (dirs[i] != Dir.Diagonal || dirs[i - 1] == Dir.Diagonal || dirs[i + 1] == Dir.Diagonal || dirs[i - 1] == dirs[i + 1]) continue;
                double length = MathUtil.Distance(v[i], v[i + 1]);
                bool shorterThanBoth = length < MathUtil.Distance(v[i - 1], v[i]) && length < MathUtil.Distance(v[i + 1], v[i + 2]);
                if (length >= eps * 3 && !shorterThanBoth) continue;
                v[i] = new Point((v[i].X + v[i + 1].X) / 2, (v[i].Y + v[i + 1].Y) / 2);
                v.RemoveAt(i + 1);
                return true;
            }
            return false;
        }

        /// <summary>Grados que gira el recorrido en <paramref name="b"/>.</summary>
        private static double AngleBetween(Point a, Point b, Point c) {
            double a1 = Math.Atan2(b.Y - a.Y, b.X - a.X), a2 = Math.Atan2(c.Y - b.Y, c.X - b.X);
            double d = Math.Abs(a2 - a1) * 180 / Math.PI;
            return d > 180 ? 360 - d : d;
        }

        /// <summary>
        /// Quita una esquina si el recorrido gira demasiado: una sola que pase de un ángulo recto (vueltas atrás, picos)
        /// o varias en el mismo sentido que sumen más de media vuelta (rectángulos cerrados, espirales, círculos).
        /// Las escaleras, que giran a un lado y al otro, se mantienen.
        /// </summary>
        private static bool RemoveSharpTurn(List<Point> v) {
            int worst = -1;
            double max = MaxTurnDegrees;
            for (int i = 1; i < v.Count - 1; i++) {
                double turn = AngleBetween(v[i - 1], v[i], v[i + 1]);
                if (turn > max) { max = turn; worst = i; }
            }
            if (worst >= 0) {
                v.RemoveAt(worst);
                return true;
            }

            double total = 0;
            for (int i = 1; i < v.Count - 1; i++) {
                total += SignedTurn(v[i - 1], v[i], v[i + 1]);
                if (Math.Abs(total) <= MaxTotalTurnDegrees) continue;
                // Se quita la menos marcada de las esquinas hasta aquí
                int best = 1;
                double min = double.MaxValue;
                for (int j = 1; j <= i; j++) {
                    double d = DistanceToSegment(v[j], v[j - 1], v[j + 1]);
                    if (d < min) { min = d; best = j; }
                }
                v.RemoveAt(best);
                return true;
            }
            return false;
        }

        /// <summary>Grados que gira el recorrido en <paramref name="b"/>: positivos en un sentido y negativos en el otro.</summary>
        private static double SignedTurn(Point a, Point b, Point c) {
            double d = (Math.Atan2(c.Y - b.Y, c.X - b.X) - Math.Atan2(b.Y - a.Y, b.X - a.X)) * 180 / Math.PI;
            while (d > 180) d -= 360;
            while (d < -180) d += 360;
            return d;
        }

        /// <summary>Quita la esquina que menos se separa de la recta entre sus vecinas.</summary>
        private static void RemoveLeastSignificant(List<Point> v) {
            int best = 1;
            double min = double.MaxValue;
            for (int i = 1; i < v.Count - 1; i++) {
                double d = DistanceToSegment(v[i], v[i - 1], v[i + 1]);
                if (d < min) { min = d; best = i; }
            }
            v.RemoveAt(best);
        }

        /// <summary>Quita los puntos repetidos y los que quedan en medio de un tramo recto.</summary>
        public static void Clean(List<Point> pts) {
            for (int i = pts.Count - 1; i >= 1; i--) {
                if (pts[i] == pts[i - 1]) pts.RemoveAt(i);
            }
            RemoveCollinear(pts);
        }

        private static void RemoveCollinear(List<Point> pts) {
            for (int i = pts.Count - 2; i >= 1; i--) {
                Point a = pts[i - 1], b = pts[i], c = pts[i + 1];
                long cross = (long)(b.X - a.X) * (c.Y - b.Y) - (long)(b.Y - a.Y) * (c.X - b.X);
                long dot = (long)(b.X - a.X) * (c.X - b.X) + (long)(b.Y - a.Y) * (c.Y - b.Y);
                if (cross == 0 && dot >= 0) pts.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Zona de la captura pixelada para ocultar lo que hay debajo. Trabaja sobre la captura original:
    /// lo dibujado antes queda tapado y lo dibujado después, encima.
    /// </summary>
    internal sealed class PixelateShape : BoxShape {

        /// <summary>Lado de cada bloque, en píxeles de la captura.</summary>
        private const int BlockSize = 12;

        /// <param name="mosaic">La captura reducida a un píxel por bloque (<see cref="CreateMosaic"/>), compartida por todas las zonas.</param>
        public PixelateShape(Bitmap mosaic) => this.mosaic = mosaic;

        private readonly Bitmap mosaic;

        /// <summary>
        /// Color medio de cada bloque de la captura (reducción de calidad alta). Se calcula una sola vez:
        /// cada zona solo amplía su trozo, sin crear imágenes nuevas al arrastrar, y los bloques
        /// quedan fijos al mover la zona o cambiarla de tamaño.
        /// </summary>
        public static Bitmap CreateMosaic(Bitmap source) {
            int w = (source.Width + BlockSize - 1) / BlockSize, h = (source.Height + BlockSize - 1) / BlockSize;
            var mosaic = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(mosaic);
            using var attrs = new ImageAttributes();
            // Sin esto, los bordes se mezclan con el exterior transparente y salen oscuros
            attrs.SetWrapMode(WrapMode.TileFlipXY);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, w, h), 0, 0, w * BlockSize, h * BlockSize, GraphicsUnit.Pixel, attrs);
            return mosaic;
        }

        protected override void AddToPath(GraphicsPath path, Rectangle r) => path.AddRectangle(r);

        public override void Draw(Graphics g) {
            Rectangle r = Rectangle.Intersect(Rect, new Rectangle(0, 0, mosaic.Width * BlockSize, mosaic.Height * BlockSize));
            if (r.Width < 1 || r.Height < 1) return;
            var src = new RectangleF((float)r.X / BlockSize, (float)r.Y / BlockSize, (float)r.Width / BlockSize, (float)r.Height / BlockSize);
            GraphicsState state = g.Save();
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(mosaic, r, src, GraphicsUnit.Pixel);
            g.Restore(state);
        }

        protected override bool HitTest(Point p, float tolerance) => Rect.Contains(p);
    }

    internal sealed class TextShape : Shape {

        private const float Padding = 4;
        private static readonly Graphics Measurer = CreateMeasurer();
        // Formato tipográfico: lo que se mide coincide exactamente con lo que se dibuja (necesario para el cursor)
        private static readonly StringFormat Format = CreateFormat();

        public Point Location { get; set; }
        public string Text { get; set; } = "";
        public const string DefaultFontFamily = "Arial";

        public string FontFamily { get; set; } = DefaultFontFamily;
        /// <summary>Altura de la fuente en píxeles de la captura.</summary>
        public float FontSize { get; set; } = 24;

        /// <summary>
        /// Ancho de la caja (sin márgenes) en el que se reparten las líneas, partiendo por palabras;
        /// null mientras no se le haya dado uno: entonces cada línea ocupa lo que mida.
        /// </summary>
        public float? WrapWidth { get; set; }

        /// <summary>Lo mínimo que se puede estrechar la caja: que quepa al menos una letra.</summary>
        public float MinWrapWidth => FontSize;

        /// <summary>Lo que ocupan los márgenes a lo ancho: Bounds.Width = ancho de la caja + esto.</summary>
        public const float HorizontalPadding = Padding * 2;

        /// <summary>
        /// Negrita si la fuente la tiene (se lee mejor sobre capturas); si no, su estilo normal.
        /// Si la fuente ya no está instalada, se usa Arial.
        /// </summary>
        public Font CreateFont() {
            try {
                using var family = new FontFamily(FontFamily);
                FontStyle style = family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold
                    : family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular
                    : family.IsStyleAvailable(FontStyle.Italic) ? FontStyle.Italic
                    : FontStyle.Bold | FontStyle.Italic;
                return new Font(family, FontSize, style, GraphicsUnit.Pixel);
            } catch (ArgumentException) {
                return new Font(DefaultFontFamily, FontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            }
        }

        private static Graphics CreateMeasurer() {
            var g = Graphics.FromImage(new Bitmap(1, 1));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            return g;
        }

        private static StringFormat CreateFormat() {
            var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            // Las líneas las reparte Wrap: cada una se mide y se dibuja sola
            format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return format;
        }

        private static float MeasureWidth(string text, Font font) => text.Length == 0 ? 0 : Measurer.MeasureString(text, font, PointF.Empty, Format).Width;

        /// <summary>Una línea tal como se dibuja: dónde empieza en <see cref="Text"/> y lo que contiene.</summary>
        private readonly struct Line {
            public Line(int start, string content) {
                Start = start;
                Content = content;
            }
            public int Start { get; }
            public string Content { get; }
        }

        private sealed class Layout {
            public Layout(Line[] lines, float lineHeight, SizeF size) {
                Lines = lines;
                LineHeight = lineHeight;
                Size = size;
            }
            public Line[] Lines { get; }
            public float LineHeight { get; }
            /// <summary>Con los márgenes.</summary>
            public SizeF Size { get; }
        }

        // Lo último repartido: el tamaño se pide en cada repintado y medir crea una fuente, así que solo se vuelve
        // a repartir si cambia el texto, la fuente o el ancho
        private (string text, string family, float size, float? wrap, Layout layout)? measured;

        private Layout GetLayout() {
            if (measured is { } m && m.text == Text && m.family == FontFamily && m.size == FontSize && m.wrap == WrapWidth) return m.layout;
            using var font = CreateFont();
            var lines = new List<Line>();
            int start = 0;
            foreach (string paragraph in Text.Split('\n')) {
                Wrap(paragraph.TrimEnd('\r'), start, font, lines);
                start += paragraph.Length + 1;
            }
            float lineHeight = font.GetHeight(Measurer);
            float width = WrapWidth ?? (Text.Length == 0 ? FontSize * 0.5f : lines.Max(l => MeasureWidth(l.Content, font)));
            var layout = new Layout(lines.ToArray(), lineHeight, new SizeF(width + HorizontalPadding, lines.Count * lineHeight + Padding * 2));
            measured = (Text, FontFamily, FontSize, WrapWidth, layout);
            return layout;
        }

        /// <summary>
        /// Reparte un párrafo en líneas que quepan en <see cref="WrapWidth"/>: se parte tras el último espacio
        /// que cabe y, si una palabra no cabe entera, por letras.
        /// </summary>
        private void Wrap(string paragraph, int start, Font font, List<Line> lines) {
            int pos = 0;
            while (WrapWidth is float max && MeasureWidth(paragraph.Substring(pos).TrimEnd(), font) > max) {
                // Cuántas letras caben (búsqueda binaria: el ancho crece con cada letra); al menos una
                int low = 1, high = paragraph.Length - pos;
                while (low < high) {
                    int mid = (low + high + 1) / 2;
                    if (MeasureWidth(paragraph.Substring(pos, mid).TrimEnd(), font) <= max) low = mid;
                    else high = mid - 1;
                }
                // El espacio se queda al final de la línea: no se ve y el cursor puede ponerse tras él
                int space = paragraph.LastIndexOf(' ', pos + low - 1, low);
                int take = space >= pos ? space - pos + 1 : low;
                lines.Add(new Line(start + pos, paragraph.Substring(pos, take)));
                pos += take;
            }
            lines.Add(new Line(start + pos, paragraph.Substring(pos)));
        }

        /// <summary>Línea vertical donde se dibuja el cursor de escritura para la posición indicada.</summary>
        public (PointF top, PointF bottom) Caret(int index) {
            Layout layout = GetLayout();
            index = MathUtil.Clamp(index, 0, Text.Length);
            // La última línea que empieza antes: donde se parte una línea, el cursor va al principio de la siguiente
            int line = Array.FindLastIndex(layout.Lines, l => l.Start <= index);
            Line current = layout.Lines[line];
            using var font = CreateFont();
            float x = MeasureWidth(current.Content.Substring(0, Math.Min(index - current.Start, current.Content.Length)), font);
            var top = new PointF(Location.X + Padding + x, Location.Y + Padding + line * layout.LineHeight);
            return (top, new PointF(top.X, top.Y + layout.LineHeight));
        }

        public override Rectangle Bounds => new(Location, Size.Ceiling(GetLayout().Size));

        public override void Offset(int dx, int dy) => Location = new Point(Location.X + dx, Location.Y + dy);

        public override void Draw(Graphics g) {
            if (Text.Length == 0) return;
            Layout layout = GetLayout();
            if (Fill is Color fill) {
                using var back = new SolidBrush(fill);
                g.FillRectangle(back, Bounds);
            }
            using var font = CreateFont();
            using var brush = new SolidBrush(Stroke);
            for (int i = 0; i < layout.Lines.Length; i++) {
                g.DrawString(layout.Lines[i].Content, font, brush, Location.X + Padding, Location.Y + Padding + i * layout.LineHeight, Format);
            }
        }

        protected override bool HitTest(Point p, float tolerance) => Bounds.Contains(p);
    }
}
