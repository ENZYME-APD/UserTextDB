using System;
using System.Collections.Generic;
using System.Linq;
using Rhino;
using Rhino.DocObjects;

namespace RhinoUserTextDatabase.Models
{
    /// <summary>
    /// In-memory index of every object's user text for one document, plus the only place that
    /// writes user text back. Lookups by Id are O(1); writes are grouped into a single undo record
    /// and use ObjectTable.ModifyAttributes, with <see cref="IsWriting"/> set so the panel can ignore
    /// the document events its own writes generate.
    /// </summary>
    public class UserTextStore
    {
        private readonly List<ObjectRowModel> _rows = new List<ObjectRowModel>();
        private readonly Dictionary<Guid, ObjectRowModel> _byId = new Dictionary<Guid, ObjectRowModel>();
        private bool _hasRemovals;

        /// <summary>Incremented on every data change so views can cache derived values (e.g. group *VARIES*).</summary>
        public static int DataVersion { get; private set; }

        public RhinoDoc? Doc { get; private set; }

        /// <summary>True while this store is writing to the document.</summary>
        public bool IsWriting { get; private set; }

        public IReadOnlyList<ObjectRowModel> Rows
        {
            get
            {
                Compact();
                return _rows;
            }
        }

        public int Count => _byId.Count;

        public static bool IsSupported(RhinoObject obj) =>
            !obj.IsDeleted && obj.ObjectType != ObjectType.Grip && !obj.IsInstanceDefinitionGeometry;

        public bool IsSameDoc(RhinoDoc? doc) =>
            doc != null && Doc != null && doc.RuntimeSerialNumber == Doc.RuntimeSerialNumber;

        public void Load(RhinoDoc? doc)
        {
            _rows.Clear();
            _byId.Clear();
            _hasRemovals = false;
            Doc = doc;
            DataVersion++;
            if (doc == null) return;

            var settings = new ObjectEnumeratorSettings
            {
                NormalObjects = true,
                LockedObjects = true,
                HiddenObjects = true,
                ActiveObjects = true,
                DeletedObjects = false
            };
            foreach (var obj in doc.Objects.GetObjectList(settings))
            {
                if (IsSupported(obj)) AddOrUpdate(obj);
            }
        }

        public ObjectRowModel? Find(Guid id) => _byId.TryGetValue(id, out var row) ? row : null;

        public ObjectRowModel AddOrUpdate(RhinoObject obj)
        {
            DataVersion++;
            if (_byId.TryGetValue(obj.Id, out var row))
            {
                row.Update(obj);
                return row;
            }
            row = new ObjectRowModel(obj);
            _byId[obj.Id] = row;
            _rows.Add(row);
            return row;
        }

        /// <summary>Removes a row. The list is compacted lazily, so deleting many objects stays O(n).</summary>
        public bool Remove(Guid id)
        {
            if (!_byId.Remove(id)) return false;
            _hasRemovals = true;
            DataVersion++;
            return true;
        }

        private void Compact()
        {
            if (!_hasRemovals) return;
            _rows.RemoveAll(r => !_byId.TryGetValue(r.ObjectId, out var current) || !ReferenceEquals(current, r));
            _hasRemovals = false;
        }

        // ---------- Writes ----------

        /// <summary>Sets (or, for an empty value, deletes) one key on many objects. Unchanged objects are skipped.</summary>
        public int SetValue(IEnumerable<ObjectRowModel> rows, string key, string? value, string undoName)
        {
            var v = value ?? string.Empty;
            var changes = new List<(ObjectRowModel, Action<ObjectAttributes>)>();
            foreach (var row in rows.Distinct())
            {
                bool needsChange = v.Length == 0
                    ? row.HasUserString(key)
                    : !(row.Values.TryGetValue(key, out var current) && current == v);
                if (!needsChange) continue;
                // A formula cell committed with its own (evaluated) result unchanged: keep the formula.
                if (row.IsFormula(key) && row.GetUserString(key) == v) continue;

                changes.Add((row, attrs =>
                {
                    if (v.Length == 0) attrs.DeleteUserString(key);
                    else attrs.SetUserString(key, v);
                }));
            }
            return Apply(changes, undoName);
        }

        public int SetName(IEnumerable<ObjectRowModel> rows, string name, string undoName)
        {
            var changes = new List<(ObjectRowModel, Action<ObjectAttributes>)>();
            foreach (var row in rows.Distinct())
            {
                if (row.ObjectName == name) continue;
                changes.Add((row, attrs => attrs.Name = name));
            }
            return Apply(changes, undoName);
        }

        /// <summary>
        /// Moves values from oldKey to newKey, only on objects that have oldKey.
        /// Objects that already hold a different non-empty value under newKey are left untouched
        /// (counted in <paramref name="conflicts"/>) so no data is overwritten.
        /// </summary>
        public int RenameKey(string oldKey, string newKey, out int conflicts)
        {
            conflicts = 0;
            var changes = new List<(ObjectRowModel, Action<ObjectAttributes>)>();
            foreach (var row in Rows)
            {
                if (!row.Values.TryGetValue(oldKey, out var value)) continue;

                if (!string.Equals(oldKey, newKey, StringComparison.Ordinal) &&
                    row.Values.TryGetValue(newKey, out var existing) &&
                    !string.IsNullOrEmpty(existing) && existing != value)
                {
                    conflicts++;
                    continue;
                }

                changes.Add((row, attrs =>
                {
                    attrs.DeleteUserString(oldKey);
                    if (!string.IsNullOrEmpty(value)) attrs.SetUserString(newKey, value);
                }));
            }
            return Apply(changes, $"UserTextDB: Rename key '{oldKey}' to '{newKey}'");
        }

        /// <summary>Recalculate "@" columns on next use (layer renamed, units changed...).</summary>
        public void InvalidateComputed()
        {
            foreach (var row in _byId.Values) row.InvalidateComputed();
            DataVersion++;
        }

        public int DeleteKey(string key)
        {
            var changes = new List<(ObjectRowModel, Action<ObjectAttributes>)>();
            foreach (var row in Rows)
            {
                if (row.HasUserString(key)) changes.Add((row, attrs => attrs.DeleteUserString(key)));
            }
            return Apply(changes, $"UserTextDB: Delete key '{key}'");
        }

        /// <summary>Applies attribute changes to many objects as one undo step and refreshes their snapshots.</summary>
        public int Apply(List<(ObjectRowModel Row, Action<ObjectAttributes> Change)> changes, string undoName)
        {
            var doc = Doc;
            if (doc == null || changes.Count == 0) return 0;

            uint undoRecord = doc.BeginUndoRecord(undoName);
            IsWriting = true;
            int modified = 0;
            try
            {
                foreach (var (row, change) in changes)
                {
                    var obj = doc.Objects.FindId(row.ObjectId);
                    if (obj == null) continue;

                    var attrs = obj.Attributes.Duplicate();
                    change(attrs);
                    if (doc.Objects.ModifyAttributes(obj, attrs, true))
                    {
                        modified++;
                        var updated = doc.Objects.FindId(row.ObjectId);
                        if (updated != null) row.Update(updated);
                    }
                }
            }
            finally
            {
                IsWriting = false;
                if (undoRecord != 0) doc.EndUndoRecord(undoRecord);
                DataVersion++;
            }
            return modified;
        }
    }
}
