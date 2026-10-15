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
        private static readonly Color[] Palette =
        {
            Color.Cyan, Color.Magenta, Color.Yellow, Color.Lime, Color.Orange, Color.HotPink
        };

        private string _activeColumn = "";
        private List<ObjectRowModel> _trackedObjects = new List<ObjectRowModel>();
        private List<DrawItem>? _cache;
        private readonly HashSet<Guid> _drawnIds = new HashSet<Guid>();
        private BoundingBox _cacheBox = BoundingBox.Empty;
        private readonly Dictionary<string, Color> _colorMap = new Dictionary<string, Color>();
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

        private Color ColorFor(string value)
        {
            if (string.IsNullOrEmpty(value)) return EmptyColor;
            if (!_colorMap.TryGetValue(value, out var color))
            {
                color = Palette[_colorMap.Count % Palette.Length];
                _colorMap[value] = color;
            }
            return color;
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

        protected override void PostDrawObjects(DrawEventArgs e)
        {
            if (!IsActive) return;
            var doc = Doc!;
            var cache = GetCache();
            if (cache.Count == 0) return;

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
