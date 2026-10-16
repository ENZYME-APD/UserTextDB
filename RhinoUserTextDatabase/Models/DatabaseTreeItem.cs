using System.Collections.Generic;
using Eto.Forms;

namespace RhinoUserTextDatabase.Models
{
    public class DatabaseTreeItem : TreeGridItem
    {
        public const string Varies = "*VARIES*";

        private Dictionary<string, string>? _groupValueCache;
        private int _cacheVersion = -1;

        public bool IsGroup { get; }
        public string GroupName { get; }
        public ObjectRowModel? RowModel { get; }

        public DatabaseTreeItem(string groupName)
        {
            IsGroup = true;
            GroupName = groupName;
        }

        public DatabaseTreeItem(ObjectRowModel rowModel)
        {
            IsGroup = false;
            GroupName = string.Empty;
            RowModel = rowModel;
        }

        public string Name => IsGroup ? GroupName : RowModel?.ObjectName ?? "";
        public string Type => IsGroup ? $"({Children.Count} items)" : RowModel?.ObjectType ?? "";

        /// <summary>
        /// Leaf: the object's value. Group: the shared value of all children, or *VARIES*.
        /// Group results are cached until the data changes, because the grid asks on every repaint.
        /// </summary>
        public string GetValue(string key)
        {
            if (!IsGroup) return RowModel?.GetUserString(key) ?? "";

            if (_groupValueCache == null || _cacheVersion != UserTextStore.DataVersion)
            {
                _groupValueCache = new Dictionary<string, string>();
                _cacheVersion = UserTextStore.DataVersion;
            }
            if (_groupValueCache.TryGetValue(key, out var cached)) return cached;

            string result = "";
            if (Children.Count > 0)
            {
                result = ((DatabaseTreeItem)Children[0]).GetValue(key);
                for (int i = 1; i < Children.Count; i++)
                {
                    if (((DatabaseTreeItem)Children[i]).GetValue(key) != result)
                    {
                        result = Varies;
                        break;
                    }
                }
            }
            _groupValueCache[key] = result;
            return result;
        }

        /// <summary>
        /// Group summary for a column (Σ total, average, min, max or count of the objects in the group).
        /// Cached until the data changes. Leaves return their own value.
        /// </summary>
        public string GetAggregate(string key, string aggregate)
        {
            if (!IsGroup || string.IsNullOrEmpty(aggregate)) return GetValue(key);

            if (_groupValueCache == null || _cacheVersion != UserTextStore.DataVersion)
            {
                _groupValueCache = new Dictionary<string, string>();
                _cacheVersion = UserTextStore.DataVersion;
            }
            var cacheKey = "\u0001" + aggregate + "\u0001" + key;
            if (_groupValueCache.TryGetValue(cacheKey, out var cached)) return cached;

            var rows = new List<ObjectRowModel>();
            CollectRows(rows);
            var values = new List<string>(rows.Count);
            foreach (var row in rows) values.Add(row.GetUserString(key));
            var result = Aggregates.Compute(aggregate, values);
            _groupValueCache[cacheKey] = result;
            return result;
        }

        /// <summary>Adds this row, or every object row under this group, to the list.</summary>
        public void CollectRows(List<ObjectRowModel> into)
        {
            if (!IsGroup)
            {
                if (RowModel != null) into.Add(RowModel);
                return;
            }
            foreach (var child in Children)
            {
                if (child is DatabaseTreeItem item) item.CollectRows(into);
            }
        }
    }
}
