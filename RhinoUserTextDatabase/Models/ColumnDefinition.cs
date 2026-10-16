using System.Collections.Generic;

namespace RhinoUserTextDatabase.Models
{
    public class ColumnDefinition
    {
        public string Key { get; set; } = "";
        public bool IsVisible { get; set; } = true;
        public bool IsDropdown { get; set; }
        public List<string> Options { get; set; } = new List<string>();

        /// <summary>How group rows summarise this column: "", Sum, Average, Min, Max or Count (see <see cref="Aggregates"/>).</summary>
        public string Aggregate { get; set; } = "";

        /// <summary>True for read-only "@" columns calculated from the object (see <see cref="ComputedColumns"/>).</summary>
        public bool IsComputed => ComputedColumns.IsComputed(Key);
    }
}
