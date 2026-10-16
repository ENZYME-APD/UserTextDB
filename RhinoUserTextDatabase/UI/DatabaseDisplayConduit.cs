using System;
using System.Collections.Generic;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;
using RhinoUserTextDatabase.Models;
using Color = System.Drawing.Color;

namespace RhinoUserTextDatabase.UI
{
    /// <summary>
    /// 3D Audit: draws tracked objects colour-coded by the value of one key.
    /// Geometry is extracted, duplicated and transformed once into a cache (rebuilt only when the
    /// tracked set or the data changes) instead of on every frame. Objects that can't be drawn
    /// (no mesh could be created) are not culled, so nothing disappears from the viewport.
    /// </summary>
    public class DatabaseDisplayConduit : DisplayConduit
    {
        private sealed class DrawItem
        {
            public Guid Id;
            public ObjectRowModel Row = null!;
            public readonly List<Mesh> Meshes = new List<Mesh>();
            public readonly List<Curve> Curves = new List<Curve>();
            public readonly List<Point3d> Points = new List<Point3d>();
            public bool IsEmpty => Meshes.Count == 0 && Curves.Count == 0 && Points.Count == 0;
        }

        private static readonly Color EmptyColor = Color.FromArgb(40, 40, 40);
        // 20 distinct colours (no greys, which are reserved for empty values).
        private static readonly Color[] Palette =
        {
            Color.FromArgb(31, 119, 180), Color.FromArgb(255, 127, 14), Color.FromArgb(44, 160, 44), Color.FromArgb(214, 39, 40),
            Color.FromArgb(148, 103, 189), Color.FromArgb(140, 86, 75), Color.FromArgb(227, 119, 194), Color.FromArgb(188, 189, 34),
            Color.FromArgb(23, 190, 207), Color.FromArgb(174, 199, 232), Color.FromArgb(255, 187, 120), Color.FromArgb(152, 223, 138),
            Color.FromArgb(255, 152, 150), Color.FromArgb(197, 176, 213), Color.FromArgb(196, 156, 148), Color.FromArgb(247, 182, 210),
            Color.FromArgb(219, 219, 141), Color.FromArgb(158, 218, 229), Color.FromArgb(57, 59, 121), Color.FromArgb(99, 121, 57)
        };
        private const int MaxLegendRows = 15;

        private string _activeColumn = "";
        private List<ObjectRowModel> _trackedObjects = new List<ObjectRowModel>();
        private List<DrawItem>? _cache;
        private readonly HashSet<Guid> _drawnIds = new HashSet<Guid>();
        private BoundingBox _cacheBox = BoundingBox.Empty;
        // Colour scheme for the active column, rebuilt when the data, column or tracked set changes.
        private readonly Dictionary<string, Color> _colorMap = new Dictionary<string, Color>();
        private readonly List<(string Label, Color Color, int Count)> _legend = new List<(string, Color, int)>();
        private int _schemeVersion = -1;
        private string _schemeColumn = "";
        private List<DrawItem>? _schemeCache;
        private bool _gradient;
        private double _min, _max;
        private readonly Dictionary<Color, DisplayMaterial> _materials = new Dictionary<Color, DisplayMaterial>();

        public RhinoDoc? Doc { get; set; }

        public string ActiveColumn
        {
            get => _activeColumn;
            set => _activeColumn = value ?? "";
        }

        public List<ObjectRowModel> TrackedObjects
        {
            get => _trackedObjects;
            set
            {
                _trackedObjects = value ?? new List<ObjectRowModel>();
                Invalidate();
            }
        }

        /// <summary>Drops the geometry cache; it is rebuilt lazily on the next draw.</summary>
        public void Invalidate()
        {
            _cache = null;
            _drawnIds.Clear();
            _cacheBox = BoundingBox.Empty;
        }

        private bool IsActive => !string.IsNullOrEmpty(_activeColumn) && Doc != null;

        private List<DrawItem> GetCache()
        {
            if (_cache != null) return _cache;

            var cache = new List<DrawItem>(_trackedObjects.Count);
            var box = BoundingBox.Empty;
            _drawnIds.Clear();
            var doc = Doc;
            if (doc != null)
            {
                foreach (var row in _trackedObjects)
                {
                    var obj = doc.Objects.FindId(row.ObjectId);
                    if (obj == null) continue;

                    var item = new DrawItem { Id = row.ObjectId, Row = row };
                    try { Collect(obj, Transform.Identity, false, item, 0); } catch { }
                    if (item.IsEmpty) continue;

                    var bb = obj.Geometry?.GetBoundingBox(true) ?? BoundingBox.Empty;
                    if (bb.IsValid) box.Union(bb);
                    cache.Add(item);
                    _drawnIds.Add(item.Id);
                }
            }
            _cacheBox = box;
            _cache = cache;
            return cache;
        }

        /// <summary>Copies drawable geometry (always duplicated, so the cache never points at document-owned data).</summary>
        private static void Collect(RhinoObject obj, Transform xform, bool transformed, DrawItem item, int depth)
        {
            if (obj?.Geometry == null || depth > 32) return;

            if (obj is InstanceObject instance)
            {
                var definition = instance.InstanceDefinition;
                if (definition == null) return;
                var childXform = xform * instance.InstanceXform;
                foreach (var child in definition.GetObjects())
                    Collect(child, childXform, true, item, depth + 1);
                return;
            }

            void AddMesh(Mesh source)
            {
                var copy = source.DuplicateMesh();
                if (transformed) copy.Transform(xform);
                item.Meshes.Add(copy);
            }

            var geometry = obj.Geometry;
            if (geometry is Mesh mesh)
            {
                AddMesh(mesh);
                return;
            }
            if (geometry is Curve curve)
            {
                var copy = curve.DuplicateCurve();
                if (transformed) copy.Transform(xform);
                item.Curves.Add(copy);
                return;
            }
            if (geometry is Point point)
            {
                var p = point.Location;
                if (transformed) p.Transform(xform);
                item.Points.Add(p);
                return;
            }

            // Breps, extrusions, SubDs: use render meshes, creating them if the object was never
            // shaded (e.g. the model has only been viewed in Wireframe).
            var meshes = obj.GetMeshes(MeshType.Render);
            if (meshes == null || meshes.Length == 0)
            {
                try
                {
                    obj.CreateMeshes(MeshType.Render, MeshingParameters.FastRenderMesh, false);
                    meshes = obj.GetMeshes(MeshType.Render);
                }
                catch { }
            }
            if (meshes == null) return;
            foreach (var m in meshes)
                if (m != null) AddMesh(m);
        }

        /// <summary>Stable across sessions (FNV-1a), unlike string.GetHashCode on .NET Core.</summary>
        private static uint StableHash(string text)
        {
            uint hash = 2166136261;
            foreach (char c in text) { hash ^= c; hash *= 16777619; }
            return hash;
        }

        /// <summary>
        /// Numeric columns with many distinct values get a blue-to-red gradient; everything else gets
        /// one palette colour per value. Each value prefers the colour its hash points to, so a value
        /// keeps its colour between sessions and files; clashes move to the next free colour.
        /// </summary>
        private void EnsureScheme(List<DrawItem> cache)
        {
            if (_schemeVersion == UserTextStore.DataVersion && _schemeColumn == _activeColumn && ReferenceEquals(_schemeCache, cache)) return;
            _schemeVersion = UserTextStore.DataVersion;
            _schemeColumn = _activeColumn;
            _schemeCache = cache;
            _colorMap.Clear();
            _legend.Clear();

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            int empty = 0;
            bool allNumeric = true;
            _min = double.MaxValue; _max = double.MinValue;
            foreach (var item in cache)
            {
                var v = item.Row.GetUserString(_activeColumn);
                if (string.IsNullOrEmpty(v)) { empty++; continue; }
                counts[v] = counts.TryGetValue(v, out var n) ? n + 1 : 1;
                if (NumberUtil.TryParse(v, out var d)) { if (d < _min) _min = d; if (d > _max) _max = d; }
                else allNumeric = false;
            }

            _gradient = allNumeric && counts.Count > 8;
            if (!_gradient)
            {
                var values = new List<string>(counts.Keys);
                values.Sort(NumberUtil.NaturalComparer.Instance);
                var used = new bool[Palette.Length];
                int usedCount = 0;
                foreach (var v in values)
                {
                    int slot = (int)(StableHash(v) % (uint)Palette.Length);
                    if (usedCount < Palette.Length)
                    {
                        while (used[slot]) slot = (slot + 1) % Palette.Length;
                        used[slot] = true;
                        usedCount++;
                    }
                    _colorMap[v] = Palette[slot];
                }
                foreach (var v in values)
                {
                    if (_legend.Count == MaxLegendRows) { _legend.Add(($"… {values.Count - MaxLegendRows} more values", EmptyColor, 0)); break; }
                    _legend.Add((v, _colorMap[v], counts[v]));
                }
            }
            else
            {
                const int steps = 5;
                for (int i = 0; i < steps; i++)
                {
                    double t = (double)i / (steps - 1);
                    double value = _min + t * (_max - _min);
                    _legend.Add((NumberUtil.Format(value), GradientColor(t), 0));
                }
            }
            if (empty > 0) _legend.Add(("(empty)", EmptyColor, empty));
        }

        private static Color GradientColor(double t)
        {
            // Hue 240° (blue) -> 0° (red) at full saturation.
            t = Math.Max(0, Math.Min(1, t));
            double hue = (1 - t) * 240.0 / 60.0;
            int sector = (int)Math.Floor(hue);
            double f = hue - sector;
            int q = (int)Math.Round(255 * (1 - f)), u = (int)Math.Round(255 * f);
            switch (sector)
            {
                case 0: return Color.FromArgb(255, u, 0);
                case 1: return Color.FromArgb(q, 255, 0);
                case 2: return Color.FromArgb(0, 255, u);
                case 3: return Color.FromArgb(0, q, 255);
                default: return Color.FromArgb(0, 0, 255);
            }
        }

        private Color ColorFor(string value)
        {
            if (string.IsNullOrEmpty(value)) return EmptyColor;
            if (_gradient)
            {
                if (!NumberUtil.TryParse(value, out var d)) return EmptyColor;
                return GradientColor(_max > _min ? (d - _min) / (_max - _min) : 0.5);
            }
            return _colorMap.TryGetValue(value, out var color) ? color : EmptyColor;
        }

        private DisplayMaterial MaterialFor(Color color)
        {
            if (!_materials.TryGetValue(color, out var material))
            {
                material = new DisplayMaterial(color, 0.0); // opaque
                _materials[color] = material;
            }
            return material;
        }

        protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
        {
            if (!IsActive) return;
            GetCache();
            if (_cacheBox.IsValid) e.IncludeBoundingBox(_cacheBox);
        }

        protected override void CalculateBoundingBoxZoomExtents(CalculateBoundingBoxEventArgs e)
        {
            CalculateBoundingBox(e);
        }

        protected override void ObjectCulling(CullObjectEventArgs e)
        {
            if (!IsActive || e.RhinoObject == null) return;
            GetCache();
            if (_drawnIds.Contains(e.RhinoObject.Id)) e.CullObject = true;
        }

        /// <summary>Legend in the bottom-left corner of each viewport.</summary>
        protected override void DrawForeground(DrawEventArgs e)
        {
            if (!IsActive) return;
            var cache = GetCache();
            if (cache.Count == 0) return;
            EnsureScheme(cache);
            if (_legend.Count == 0) return;

            const int pad = 8, rowHeight = 18, swatch = 12, textHeight = 12, width = 230;
            int rows = _legend.Count + 1; // + title
            var bounds = e.Viewport.Bounds;
            int height = rows * rowHeight + pad * 2;
            int left = bounds.Left + 12;
            int top = bounds.Bottom - 12 - height;
            if (top < bounds.Top) top = bounds.Top;

            var display = e.Display;
            display.Draw2dRectangle(new System.Drawing.Rectangle(left, top, width, height), Color.FromArgb(160, 160, 160), 1, Color.FromArgb(235, 255, 255, 255));
            display.Draw2dText($"3D Audit: {_activeColumn}", Color.Black, new Point2d(left + pad, top + pad), false, textHeight);
            for (int i = 0; i < _legend.Count; i++)
            {
                var (label, color, count) = _legend[i];
                int y = top + pad + (i + 1) * rowHeight;
                display.Draw2dRectangle(new System.Drawing.Rectangle(left + pad, y + 2, swatch, swatch), Color.FromArgb(90, 90, 90), 1, color);
                var text = label.Length > 26 ? label.Substring(0, 25) + "…" : label;
                if (count > 0) text += $"  ({count})";
                display.Draw2dText(text, Color.Black, new Point2d(left + pad + swatch + 6, y), false, textHeight);
            }
        }

        protected override void PostDrawObjects(DrawEventArgs e)
        {
            if (!IsActive) return;
            var doc = Doc!;
            var cache = GetCache();
            if (cache.Count == 0) return;
            EnsureScheme(cache);

            var selected = new HashSet<Guid>();
            foreach (var obj in doc.Objects.GetSelectedObjects(false, false)) selected.Add(obj.Id);
            var selectedColor = Rhino.ApplicationSettings.AppearanceSettings.SelectedObjectColor;

            var display = e.Display;
            var oldBias = display.ZBiasMode;
            display.ZBiasMode = ZBiasMode.TowardsCamera;
            display.PushDepthTesting(true);
            try
            {
                foreach (var item in cache)
                {
                    var color = ColorFor(item.Row.GetUserString(_activeColumn));
                    var material = MaterialFor(color);
                    bool isSelected = selected.Contains(item.Id);

                    foreach (var mesh in item.Meshes)
                    {
                        display.DrawMeshShaded(mesh, material);
                        if (isSelected) display.DrawMeshWires(mesh, selectedColor, 2);
                    }
                    foreach (var curve in item.Curves)
                    {
                        display.DrawCurve(curve, color, 3);
                        if (isSelected) display.DrawCurve(curve, selectedColor, 4);
                    }
                    foreach (var p in item.Points)
                    {
                        display.DrawPoint(p, color);
                        if (isSelected) display.DrawPoint(p, PointStyle.ControlPoint, 5, selectedColor);
                    }
                }
            }
            finally
            {
                display.PopDepthTesting();
                display.ZBiasMode = oldBias;
            }
        }
    }
}
