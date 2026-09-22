using System.Collections.Generic;
using Rhino.Display;
using RhinoUserTextDatabase.Models;

namespace RhinoUserTextDatabase.UI
{
    public class DatabaseDisplayConduit : DisplayConduit
    {
        public string ActiveColumn { get; set; } = "";
        
        private List<ObjectRowModel> _trackedObjects = new List<ObjectRowModel>();
        public List<ObjectRowModel> TrackedObjects 
        { 
            get => _trackedObjects; 
            set 
            { 
                _trackedObjects = value; 
                _trackedIds.Clear();
                if (_trackedObjects != null) {
                    foreach(var o in _trackedObjects) _trackedIds.Add(o.ObjectId);
                }
            } 
        }
        private HashSet<System.Guid> _trackedIds = new HashSet<System.Guid>();
        
        private Dictionary<string, System.Drawing.Color> _colorMap = new Dictionary<string, System.Drawing.Color>();
        private Dictionary<System.Drawing.Color, DisplayMaterial> _materials = new Dictionary<System.Drawing.Color, DisplayMaterial>();
        private System.Drawing.Color[] _palette = new[] 
        { 
            System.Drawing.Color.Cyan, 
            System.Drawing.Color.Magenta, 
            System.Drawing.Color.Yellow, 
            System.Drawing.Color.Lime, 
            System.Drawing.Color.Orange, 
            System.Drawing.Color.HotPink 
        };
        
        protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
        {
            if (string.IsNullOrEmpty(ActiveColumn) || TrackedObjects == null) return;
            
            Rhino.Geometry.BoundingBox bbox = Rhino.Geometry.BoundingBox.Empty;
            foreach (var obj in TrackedObjects)
            {
                var rhObj = Rhino.RhinoDoc.ActiveDoc.Objects.FindId(obj.ObjectId);
                if (rhObj != null && rhObj.Geometry != null)
                {
                    bbox.Union(rhObj.Geometry.GetBoundingBox(true));
                }
            }
            if (bbox.IsValid)
            {
                e.IncludeBoundingBox(bbox);
            }
        }

        protected override void CalculateBoundingBoxZoomExtents(CalculateBoundingBoxEventArgs e)
        {
            this.CalculateBoundingBox(e);
        }

        protected override void ObjectCulling(CullObjectEventArgs e)
        {
            if (string.IsNullOrEmpty(ActiveColumn) || TrackedObjects == null) return;
            if (_trackedIds.Contains(e.RhinoObject.Id))
            {
                e.CullObject = true;
            }
        }

        private void DrawObjectRecursive(Rhino.DocObjects.RhinoObject rhObj, Rhino.Geometry.Transform xform, DisplayMaterial mat, System.Drawing.Color color, DisplayPipeline display, bool isSelected)
        {
            if (rhObj == null || rhObj.Geometry == null) return;

            if (rhObj is Rhino.DocObjects.InstanceObject instObj)
            {
                var newXform = xform * instObj.InstanceXform;
                var def = instObj.InstanceDefinition;
                if (def != null)
                {
                    foreach (var childObj in def.GetObjects())
                    {
                        DrawObjectRecursive(childObj, newXform, mat, color, display, isSelected);
                    }
                }
                return;
            }

            // Normal geometry
            var meshes = rhObj.GetMeshes(Rhino.Geometry.MeshType.Render);
            if (meshes != null && meshes.Length > 0)
            {
                foreach (var mesh in meshes)
                {
                    var m = mesh.DuplicateMesh();
                    m.Transform(xform);
                    display.DrawMeshShaded(m, mat);
                    if (isSelected)
                    {
                        display.DrawMeshWires(m, Rhino.ApplicationSettings.AppearanceSettings.SelectedObjectColor, 2);
                    }
                }
            }
            else if (rhObj.Geometry is Rhino.Geometry.Curve curve)
            {
                var c = curve.DuplicateCurve();
                c.Transform(xform);
                display.DrawCurve(c, color, 3);
                if (isSelected)
                {
                    display.DrawCurve(c, Rhino.ApplicationSettings.AppearanceSettings.SelectedObjectColor, 4);
                }
            }
            else if (rhObj.Geometry is Rhino.Geometry.Point pt)
            {
                var p = new Rhino.Geometry.Point3d(pt.Location);
                p.Transform(xform);
                display.DrawPoint(p, color);
                if (isSelected)
                {
                    display.DrawPoint(p, Rhino.Display.PointStyle.ControlPoint, 5, Rhino.ApplicationSettings.AppearanceSettings.SelectedObjectColor);
                }
            }
        }
        
        protected override void PostDrawObjects(DrawEventArgs e)
        {
            if (string.IsNullOrEmpty(ActiveColumn) || TrackedObjects == null) return;
            
            var oldBias = e.Display.ZBiasMode;
            e.Display.ZBiasMode = ZBiasMode.TowardsCamera;
            e.Display.PushDepthTesting(true);

            foreach (var obj in TrackedObjects)
            {
                var val = obj.GetUserString(ActiveColumn);
                System.Drawing.Color color;
                
                if (string.IsNullOrEmpty(val))
                {
                    color = System.Drawing.Color.FromArgb(40, 40, 40); // Dark Gray for empty data
                }
                else
                {
                    if (!_colorMap.ContainsKey(val))
                    {
                        _colorMap[val] = _palette[_colorMap.Count % _palette.Length];
                    }
                    color = _colorMap[val];
                }
                
                if (!_materials.ContainsKey(color))
                {
                    _materials[color] = new DisplayMaterial(color, 0.0); // Opaque
                }
                var mat = _materials[color];

                var rhObj = Rhino.RhinoDoc.ActiveDoc.Objects.FindId(obj.ObjectId);
                if (rhObj != null)
                {
                    bool isSelected = rhObj.IsSelected(false) > 0;
                    DrawObjectRecursive(rhObj, Rhino.Geometry.Transform.Identity, mat, color, e.Display, isSelected);
                }
            }

            e.Display.PopDepthTesting();
            e.Display.ZBiasMode = oldBias;
        }
    }
}
