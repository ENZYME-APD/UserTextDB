using System;
using System.Collections.Generic;
using Rhino;
using Rhino.DocObjects;

namespace RhinoUserTextDatabase.Models
{
    /// <summary>
    /// Cached snapshot of one Rhino object's name, type and user text.
    /// Only the object Id is kept, never the RhinoObject: Rhino replaces the RhinoObject instance
    /// every time its attributes change, so a stored reference goes stale after the first edit.
    /// All writes go through <see cref="UserTextStore"/> so they are batched into one undo step.
    ///
    /// Values come in two forms:
    /// - raw (<see cref="GetRawValue"/>): exactly what is stored, e.g. a text field formula
    ///   like %&lt;Area("…")&gt;%. Used for editing comparisons, renames and CSV round trips.
    /// - display (<see cref="GetUserString"/>): what the user sees, with formulas evaluated and
    ///   computed "@" columns calculated. Used for the grid, search, sort, grouping and 3D Audit.
    /// </summary>
    public class ObjectRowModel
    {
        private readonly RhinoDoc? _doc;
        private Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);
        private Dictionary<string, string>? _evaluated;          // formula keys -> evaluated text
        private Dictionary<string, string>? _computed;           // "@" keys -> calculated text

        public ObjectRowModel(RhinoObject rhinoObject)
        {
            ObjectId = rhinoObject.Id;
            _doc = rhinoObject.Document;
            Update(rhinoObject);
        }

        public Guid ObjectId { get; }
        public string ObjectName { get; private set; } = "Unnamed";
        public string ObjectType { get; private set; } = "";

        /// <summary>Raw stored user text.</summary>
        public IReadOnlyDictionary<string, string> Values => _values;

        public bool HasAnyValue
        {
            get
            {
                foreach (var v in _values.Values)
                    if (!string.IsNullOrEmpty(v)) return true;
                return false;
            }
        }

        public static bool IsFormulaText(string? value) =>
            value != null && value.IndexOf("%<", StringComparison.Ordinal) >= 0 && value.IndexOf(">%", StringComparison.Ordinal) >= 0;

        /// <summary>Refreshes the snapshot from the current document object.</summary>
        public void Update(RhinoObject rhinoObject)
        {
            ObjectName = rhinoObject.Name ?? "Unnamed";
            ObjectType = rhinoObject.ObjectType.ToString();

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, string>? evaluated = null;
            var userStrings = rhinoObject.Attributes.GetUserStrings();
            foreach (string? key in userStrings.AllKeys)
            {
                if (key == null) continue;
                var raw = userStrings[key] ?? string.Empty;
                values[key] = raw;
                if (IsFormulaText(raw))
                {
                    evaluated ??= new Dictionary<string, string>(StringComparer.Ordinal);
                    evaluated[key] = Evaluate(raw, rhinoObject);
                }
            }
            _values = values;
            _evaluated = evaluated;
            _computed = null; // geometry or attributes changed: recalculate on demand
        }

        /// <summary>Forgets calculated "@" values (e.g. after a layer was renamed).</summary>
        public void InvalidateComputed() => _computed = null;

        private static string Evaluate(string formula, RhinoObject obj)
        {
            try
            {
                var result = RhinoApp.ParseTextField(formula, obj, null);
                return string.IsNullOrEmpty(result) ? formula : result;
            }
            catch
            {
                return formula;
            }
        }

        /// <summary>The value as shown in the grid (formulas evaluated, "@" columns calculated).</summary>
        public string GetUserString(string key)
        {
            if (key == "Name") return ObjectName;
            if (key == "Type") return ObjectType;
            if (ComputedColumns.IsComputed(key)) return GetComputed(key);
            if (_evaluated != null && _evaluated.TryGetValue(key, out var shown)) return shown;
            return _values.TryGetValue(key, out var value) ? value : string.Empty;
        }

        /// <summary>The value exactly as stored in the object's user text.</summary>
        public string GetRawValue(string key) => _values.TryGetValue(key, out var value) ? value : string.Empty;

        public bool IsFormula(string key) => _evaluated != null && _evaluated.ContainsKey(key);

        public bool HasUserString(string key) => _values.ContainsKey(key);

        private string GetComputed(string key)
        {
            _computed ??= new Dictionary<string, string>(StringComparer.Ordinal);
            if (_computed.TryGetValue(key, out var cached)) return cached;

            var obj = _doc?.Objects.FindId(ObjectId);
            var value = obj == null ? "" : ComputedColumns.Compute(obj, key);
            _computed[key] = value;
            return value;
        }
    }
}
