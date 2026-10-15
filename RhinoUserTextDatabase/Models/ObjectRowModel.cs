using System;
using System.Collections.Generic;
using Rhino.DocObjects;

namespace RhinoUserTextDatabase.Models
{
    /// <summary>
    /// Cached snapshot of one Rhino object's name, type and user text.
    /// Only the object Id is kept, never the RhinoObject: Rhino replaces the RhinoObject instance
    /// every time its attributes change, so a stored reference goes stale after the first edit.
    /// All writes go through <see cref="UserTextStore"/> so they are batched into one undo step.
    /// </summary>
    public class ObjectRowModel
    {
        private Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);

        public ObjectRowModel(RhinoObject rhinoObject)
        {
            ObjectId = rhinoObject.Id;
            Update(rhinoObject);
        }

        public Guid ObjectId { get; }
        public string ObjectName { get; private set; } = "Unnamed";
        public string ObjectType { get; private set; } = "";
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

        /// <summary>Refreshes the snapshot from the current document object.</summary>
        public void Update(RhinoObject rhinoObject)
        {
            ObjectName = rhinoObject.Name ?? "Unnamed";
            ObjectType = rhinoObject.ObjectType.ToString();

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var userStrings = rhinoObject.Attributes.GetUserStrings();
            foreach (string? key in userStrings.AllKeys)
            {
                if (key == null) continue;
                values[key] = userStrings[key] ?? string.Empty;
            }
            _values = values;
        }

        public string GetUserString(string key)
        {
            if (key == "Name") return ObjectName;
            if (key == "Type") return ObjectType;
            return _values.TryGetValue(key, out var value) ? value : string.Empty;
        }

        public bool HasUserString(string key) => _values.ContainsKey(key);
    }
}
