using System;
using System.Collections.Generic;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace RhinoUserTextDatabase.Models
{
    /// <summary>
    /// Read-only columns calculated from the object itself rather than stored as user text.
    /// Keys start with "@" so they can't collide with real user text keys. Geometry values are in
    /// model units and include the contents of block instances (nested blocks too).
    /// </summary>
    public static class ComputedColumns
    {
        public const string Layer = "@Layer";
        public const string Block = "@Block";
        public const string Area = "@Area";
        public const string Volume = "@Volume";
        public const string Length = "@Length";
        public const string BaseZ = "@Base Z";

        public static readonly string[] All = { Layer, Block, Area, Volume, Length, BaseZ };

        /// <summary>Numeric columns, totalled in group rows by default.</summary>
        public static readonly HashSet<string> Summable = new HashSet<string>(StringComparer.Ordinal) { Area, Volume, Length };

        public static bool IsComputed(string key) => key.Length > 1 && key[0] == '@' && Array.IndexOf(All, key) >= 0;

        public static string DefaultAggregate(string key) => Summable.Contains(key) ? Aggregates.Sum : "";

        /// <summary>Calculates one column for an object. Returns "" when it doesn't apply (e.g. Volume of a curve).</summary>
        public static string Compute(RhinoObject obj, string key)
        {
            try
            {
                switch (key)
                {
                    case Layer:
                        {
                            var doc = obj.Document;
                            int index = obj.Attributes.LayerIndex;
                            if (doc == null || index < 0 || index >= doc.Layers.Count) return "";
                            return doc.Layers[index]?.FullPath ?? "";
                        }
                    case Block:
                        return obj is InstanceObject instance ? instance.InstanceDefinition?.Name ?? "" : "";
                    case BaseZ:
                        {
                            var box = BoundingBoxOf(obj, Transform.Identity, 0);
                            return box.IsValid ? NumberUtil.Format(box.Min.Z) : "";
                        }
                    case Area:
                    case Volume:
                    case Length:
                        {
                            double total = 0;
                            bool any = false;
                            Accumulate(obj, Transform.Identity, false, key, ref total, ref any, 0);
                            return any ? NumberUtil.Format(total) : "";
                        }
                }
            }
            catch (Exception ex)
            {
                RhinoApp.WriteLine($"UserText DB: could not compute {key} for {obj.Id}: {ex.Message}");
            }
            return "";
        }

        private static BoundingBox BoundingBoxOf(RhinoObject obj, Transform xform, int depth)
        {
            var box = BoundingBox.Empty;
            if (obj?.Geometry == null || depth > 32) return box;
            if (obj is InstanceObject instance)
            {
                var definition = instance.InstanceDefinition;
                if (definition == null) return box;
                var childXform = xform * instance.InstanceXform;
                foreach (var child in definition.GetObjects())
                    box.Union(BoundingBoxOf(child, childXform, depth + 1));
                return box;
            }
            return obj.Geometry.GetBoundingBox(xform);
        }

        private static void Accumulate(RhinoObject obj, Transform xform, bool transformed, string key, ref double total, ref bool any, int depth)
        {
            if (obj?.Geometry == null || depth > 32) return;

            if (obj is InstanceObject instance)
            {
                var definition = instance.InstanceDefinition;
                if (definition == null) return;
                var childXform = xform * instance.InstanceXform;
                foreach (var child in definition.GetObjects())
                    Accumulate(child, childXform, true, key, ref total, ref any, depth + 1);
                return;
            }

            var geometry = obj.Geometry;
            if (transformed)
            {
                geometry = geometry.Duplicate();
                if (geometry == null || !geometry.Transform(xform)) return;
            }

            if (Measure(geometry, key, out double value))
            {
                total += value;
                any = true;
            }
        }

        private static bool Measure(GeometryBase geometry, string key, out double value)
        {
            value = 0;
            switch (key)
            {
                case Length:
                    if (geometry is Curve curve) { value = curve.GetLength(); return true; }
                    return false;

                case Area:
                    {
                        AreaMassProperties? amp = null;
                        if (geometry is Brep brep) amp = AreaMassProperties.Compute(brep);
                        else if (geometry is Extrusion extrusion) amp = AreaMassProperties.Compute(extrusion);
                        else if (geometry is Surface surface) amp = AreaMassProperties.Compute(surface);
                        else if (geometry is Mesh mesh) amp = AreaMassProperties.Compute(mesh);
                        else if (geometry is Hatch hatch) amp = AreaMassProperties.Compute(hatch);
                        // Closed planar curves (plots, footprints) report the area they enclose.
                        else if (geometry is Curve c && c.IsClosed && c.IsPlanar()) amp = AreaMassProperties.Compute(c);
                        if (amp == null) return false;
                        value = amp.Area;
                        return true;
                    }

                case Volume:
                    {
                        VolumeMassProperties? vmp = null;
                        if (geometry is Brep brep && brep.IsSolid) vmp = VolumeMassProperties.Compute(brep);
                        else if (geometry is Extrusion extrusion && extrusion.IsSolid) vmp = VolumeMassProperties.Compute(extrusion);
                        else if (geometry is Mesh mesh && mesh.IsClosed) vmp = VolumeMassProperties.Compute(mesh);
                        if (vmp == null) return false;
                        value = Math.Abs(vmp.Volume);
                        return true;
                    }
            }
            return false;
        }
    }

    /// <summary>How a column is summarised in group rows.</summary>
    public static class Aggregates
    {
        public const string None = "";
        public const string Sum = "Sum";
        public const string Average = "Average";
        public const string Min = "Min";
        public const string Max = "Max";
        public const string Count = "Count";

        public static readonly string[] All = { None, Sum, Average, Min, Max, Count };

        /// <summary>
        /// Summarises the numeric values; non-numeric and empty values are ignored ("Count" counts
        /// non-empty values). Returns "" when nothing could be summarised.
        /// </summary>
        public static string Compute(string aggregate, IEnumerable<string> values)
        {
            int count = 0, numeric = 0;
            double sum = 0, min = double.MaxValue, max = double.MinValue;
            foreach (var v in values)
            {
                if (string.IsNullOrEmpty(v)) continue;
                count++;
                if (!NumberUtil.TryParse(v, out var d)) continue;
                numeric++;
                sum += d;
                if (d < min) min = d;
                if (d > max) max = d;
            }

            switch (aggregate)
            {
                case Count: return count > 0 ? $"n = {count}" : "";
                case Sum: return numeric > 0 ? "Σ " + NumberUtil.Format(sum) : "";
                case Average: return numeric > 0 ? "avg " + NumberUtil.Format(sum / numeric) : "";
                case Min: return numeric > 0 ? "min " + NumberUtil.Format(min) : "";
                case Max: return numeric > 0 ? "max " + NumberUtil.Format(max) : "";
                default: return "";
            }
        }
    }
}
