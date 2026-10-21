using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Eto.Forms;
using Eto.Drawing;
using Rhino;
using Rhino.UI;
using Rhino.DocObjects;
using RhinoUserTextDatabase.Models;

namespace RhinoUserTextDatabase.UI
{
    [Guid("A1B2C3D4-E5F6-4789-9A0B-1C2D3E4F5A6B")]
    public class UserTextDatabasePanel : Panel, IPanel
    {
        public static Guid PanelId => typeof(UserTextDatabasePanel).GUID;

        private TreeGridView _grid;
        private Panel _gridContainer;
        private Label _statsLabel;
        private TreeGridItemCollection _dataStore;
        private int _displayedObjectCount = 0;
        private int _lastEditedColumn = 2;
        private List<ColumnDefinition> _columns;
        private readonly UserTextStore _store = new UserTextStore();
        private IReadOnlyList<ObjectRowModel> _rawObjects => _store.Rows;
        private RhinoDoc? Doc => _store.Doc;

        // Document events are queued here and processed once when Rhino goes idle, so a command
        // that adds or changes thousands of objects triggers one grid refresh instead of thousands.
        private readonly HashSet<Guid> _dirtyIds = new HashSet<Guid>();
        private bool _pendingReload = false;
        private bool _pendingGridRefresh = false;
        private bool _idleScheduled = false;
        private bool _statsScheduled = false;
        private bool _subscribed = false;
        private DropDown _groupDropdown1;
        private DropDown _groupDropdown2;
        private DropDown _groupDropdown3;
        private DropDown _viewStatesDropDown;
        private TextBox _newStateNameTextBox;
        private DropDown _sortByDropDown;
        private DropDown _editColumnDropDown;
        private GridView _settingsGrid;
        private System.Collections.ObjectModel.ObservableCollection<ColumnDefinition> _settingsDataStore;
        private TextBox _newKeyTextBox;
        
        private DatabaseDisplayConduit _conduit;
        private DropDown _auditColumnDropDown;

        private TextBox _filterTextBox;
        private Eto.Forms.UITimer _searchTimer;
        private ToggleButton _regexToggle;
        private CheckBox _showSelectedOnlyCheckbox;
        private CheckBox _showVisibleOnlyCheckbox;
        private CheckBox _hideTypeCheckbox;
        private DropDown _selectKeyDropDown;
        private DropDown _selectValueDropDown;
        private CheckBox _syncSelectionCheckbox;
        private CheckBox _showNameColumnCheckbox;
        private CheckBox _showTypeColumnCheckbox;
        private CheckBox _hideEmptyObjectsCheckbox;
        private CheckBox _hideLockedCheckbox;
        private bool _isUpdatingSelection = false;
        private bool _isUpdatingDropdowns = false;
        private bool _isBulkUpdating = false;
        private bool _isPanelVisible = true;
        private Rhino.Display.DisplayModeDescription _savedDisplayMode;
        public UserTextDatabasePanel()
        {
            this.UseRhinoStyle();

            _dataStore = new TreeGridItemCollection();
            // No hardcoded default columns: they were being written into every document's schema.
            _columns = new List<ColumnDefinition>();
            
            _groupDropdown1 = new DropDown();
            _groupDropdown2 = new DropDown();
            _groupDropdown3 = new DropDown();
            _groupDropdown1.SelectedIndexChanged += (s, e) => { if (!_isUpdatingDropdowns) RefreshGrid(); };
            _groupDropdown2.SelectedIndexChanged += (s, e) => { if (!_isUpdatingDropdowns) RefreshGrid(); };
            _groupDropdown3.SelectedIndexChanged += (s, e) => { if (!_isUpdatingDropdowns) RefreshGrid(); };
            
            _sortByDropDown = new DropDown();
            _sortByDropDown.SelectedIndexChanged += (s, e) => { if (!_isUpdatingDropdowns) RefreshGrid(); };
            
            _editColumnDropDown = new DropDown();
            var overrideValueContainer = new Panel();
            var btnApplyOverride = new Button { Text = "Apply to Selected" };
            var newKeyTextBox = new TextBox { PlaceholderText = "Key Name" };
            var optionsTextBox = new TextBox { PlaceholderText = "Options (comma sep)" };
            var addKeyButton = new Button { Text = "Save" };
            var removeKeyButton = new Button { Text = "Remove" };

            _conduit = new DatabaseDisplayConduit();
            _auditColumnDropDown = new DropDown();
            _auditColumnDropDown.SelectedIndexChanged += (s, e) =>
            {
                if (_isUpdatingDropdowns) return;
                
                var activeView = Doc?.Views.ActiveView;

                if (_auditColumnDropDown.SelectedIndex > 0)
                {
                    _conduit.Doc = Doc;
                    _conduit.ActiveColumn = _auditColumnDropDown.SelectedKey ?? "";
                    _conduit.Invalidate();
                    _conduit.Enabled = true;

                    if (activeView != null && _savedDisplayMode == null)
                    {
                        _savedDisplayMode = activeView.ActiveViewport.DisplayMode;
                        // Look up by Id, not by English name, so it also works in localized Rhino.
                        var wireframe = Rhino.Display.DisplayModeDescription.GetDisplayMode(Rhino.Display.DisplayModeDescription.WireframeId);
                        if (wireframe != null) activeView.ActiveViewport.DisplayMode = wireframe;
                    }
                }
                else
                {
                    _conduit.Enabled = false;
                    
                    if (activeView != null && _savedDisplayMode != null)
                    {
                        activeView.ActiveViewport.DisplayMode = _savedDisplayMode;
                        _savedDisplayMode = null;
                    }
                }
                Doc?.Views.Redraw();
            };


            Control? currentOverrideInput = null;
            
            _editColumnDropDown.SelectedIndexChanged += (s, e) =>
            {
                if (_isUpdatingDropdowns) return;
                if (_editColumnDropDown.SelectedIndex > 0)
                {
                    var selectedKey = _editColumnDropDown.Items[_editColumnDropDown.SelectedIndex].Text;
                    var colDef = _columns.FirstOrDefault(c => c.Key == selectedKey);
                    
                    if (colDef == null) return;
                    newKeyTextBox.Text = colDef.Key;
                    optionsTextBox.Text = string.Join(", ", colDef.Options);
                    
                    if (colDef.IsDropdown)
                    {
                        var dd = new DropDown();
                        dd.Items.Add("");
                        foreach (var o in colDef.Options) dd.Items.Add(o);
                        dd.SelectedIndex = 0;
                        currentOverrideInput = dd;
                    }
                    else
                    {
                        currentOverrideInput = new TextBox();
                    }
                    overrideValueContainer.Content = currentOverrideInput;
                }
                else
                {
                    newKeyTextBox.Text = string.Empty;
                    optionsTextBox.Text = string.Empty;
                    currentOverrideInput = new TextBox { Enabled = false };
                    overrideValueContainer.Content = currentOverrideInput;
                }
            };
            btnApplyOverride.Click += (s, e) =>
            {
                if (_editColumnDropDown.SelectedIndex <= 0 || currentOverrideInput == null) return;
                
                var selectedKey = _editColumnDropDown.Items[_editColumnDropDown.SelectedIndex].Text;
                var colDef = _columns.FirstOrDefault(c => c.Key == selectedKey);
                if (colDef == null) return;
                var colKey = colDef.Key;
                string val = "";
                if (currentOverrideInput is DropDown dd) val = dd.SelectedKey ?? "";
                if (currentOverrideInput is TextBox tb) val = tb.Text;
                
                var targets = new List<ObjectRowModel>();
                foreach (var id in GetRhinoSelectedIds())
                {
                    var row = _store.Find(id);
                    if (row != null) targets.Add(row);
                }
                if (targets.Count == 0 && _grid != null)
                {
                    foreach (var item in _grid.SelectedItems.OfType<DatabaseTreeItem>()) item.CollectRows(targets);
                }

                if (targets.Count == 0)
                {
                    Eto.Forms.MessageBox.Show("No objects selected in Grid or Rhino!");
                    return;
                }

                _store.SetValue(targets, colKey, val, $"UserTextDB: Set '{colKey}'");
                AfterValuesChanged(colKey);
            };

            
            _newKeyTextBox = new TextBox { PlaceholderText = "New Column Key..." };
            var btnAddColumn = new Button { Text = "Add Column" };
            
            _settingsDataStore = new System.Collections.ObjectModel.ObservableCollection<ColumnDefinition>();
            _settingsGrid = new GridView { ShowHeader = true, GridLines = GridLines.Both, DataStore = _settingsDataStore };
            
            _settingsGrid.Columns.Add(new GridColumn { HeaderText = "Visible", Editable = true, DataCell = new CheckBoxCell { Binding = Binding.Property<ColumnDefinition, bool?>(c => c.IsVisible) } });
            
            _settingsGrid.Columns.Add(new GridColumn { HeaderText = "Key Name", Editable = true, DataCell = new TextBoxCell { Binding = Binding.Property<ColumnDefinition, string>(c => c.Key) } });
            
            _settingsGrid.Columns.Add(new GridColumn { HeaderText = "Dropdown?", Editable = true, DataCell = new CheckBoxCell { Binding = Binding.Property<ColumnDefinition, bool?>(c => c.IsDropdown) } });
            
            var optionsBinding = Binding.Delegate<ColumnDefinition, string>(
                c => string.Join(", ", c.Options),
                (c, val) => {
                    c.Options = val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(o => o.Trim()).ToList();
                    c.IsDropdown = c.Options.Count > 0;
                }
            );
            _settingsGrid.Columns.Add(new GridColumn { HeaderText = "Options (comma sep)", Editable = true, DataCell = new TextBoxCell { Binding = optionsBinding } });

            // How group rows summarise the column (Σ, average, min, max, count).
            var aggregateChoices = new List<string> { "None", Aggregates.Sum, Aggregates.Average, Aggregates.Min, Aggregates.Max, Aggregates.Count };
            _settingsGrid.Columns.Add(new GridColumn
            {
                HeaderText = "Group Total",
                Editable = true,
                DataCell = new ComboBoxCell
                {
                    DataStore = aggregateChoices,
                    Binding = Binding.Delegate<ColumnDefinition, object>(
                        c => string.IsNullOrEmpty(c.Aggregate) ? "None" : c.Aggregate,
                        (c, val) => { var v = val?.ToString() ?? ""; c.Aggregate = v == "None" ? "" : v; })
                }
            });

            string? oldKey = null;
            _settingsGrid.CellEditing += (s, e) => {
                if (e.Column == 1) { oldKey = ((ColumnDefinition)e.Item).Key; }
            };

            _settingsGrid.CellEdited += (s, e) => {
                var colDef = (ColumnDefinition)e.Item;

                // Rename: only objects that actually have the old key are touched, and an object that
                // already holds a different value under the new key is never overwritten.
                if (e.Column == 1 && oldKey != null && ComputedColumns.IsComputed(oldKey))
                {
                    colDef.Key = oldKey;
                    oldKey = null;
                    Eto.Forms.MessageBox.Show("Columns starting with '@' are calculated from the geometry and can't be renamed.", "Rename Key", MessageBoxButtons.OK, MessageBoxType.Information);
                    RefreshSettingsGrid();
                    return;
                }
                if (e.Column == 2 && colDef.IsComputed && colDef.IsDropdown)
                {
                    colDef.IsDropdown = false;
                    RefreshSettingsGrid();
                    return;
                }

                if (e.Column == 1 && oldKey != null)
                {
                    var renameFrom = oldKey;
                    oldKey = null;
                    colDef.Key = (colDef.Key ?? "").Trim();
                    var newKey = colDef.Key;

                    if (newKey != renameFrom)
                    {
                        if (newKey.Length == 0 || IsReservedKey(newKey))
                        {
                            colDef.Key = renameFrom;
                            Eto.Forms.MessageBox.Show($"'{newKey}' can't be used as a key name.", "Rename Key", MessageBoxButtons.OK, MessageBoxType.Warning);
                            RefreshSettingsGrid();
                            return;
                        }

                        _store.RenameKey(renameFrom, newKey, out int conflicts);

                        // Renaming onto an existing column merges into it instead of creating a duplicate.
                        var duplicate = _columns.FirstOrDefault(c => c != colDef && c.Key.Equals(newKey, StringComparison.Ordinal));
                        if (duplicate != null) _columns.Remove(colDef);

                        if (conflicts > 0)
                        {
                            // Those objects keep their value under the old key, so keep that column.
                            if (!_columns.Any(c => c.Key.Equals(renameFrom, StringComparison.Ordinal)))
                                _columns.Add(new ColumnDefinition { Key = renameFrom });
                            Eto.Forms.MessageBox.Show(
                                $"{conflicts} object(s) already had a different value for '{newKey}'. They were left unchanged and still use '{renameFrom}'.",
                                "Rename Key", MessageBoxButtons.OK, MessageBoxType.Warning);
                        }
                    }
                }
                
                // Auto-populate unique values when toggled to Dropdown
                if (e.Column == 2 && colDef.IsDropdown) {
                    var uniqueValues = new System.Collections.Generic.HashSet<string>();
                    foreach (var obj in _rawObjects) {
                        string val = obj.GetUserString(colDef.Key);
                        if (!string.IsNullOrEmpty(val)) {
                            uniqueValues.Add(val);
                        }
                    }
                    if (uniqueValues.Count > 0) {
                        var existing = colDef.Options ?? new System.Collections.Generic.List<string>();
                        colDef.Options = existing.Union(uniqueValues).Distinct().OrderBy(x => x).ToList();
                    }
                }
                
                SaveSchema();
                if (e.Column == 0)
                {
                    var targetCol = _grid?.Columns.FirstOrDefault(c => c.HeaderText == colDef.Key);
                    if (targetCol != null) targetCol.Visible = colDef.IsVisible;
                    UpdateDynamicDropdowns();
                    return; // Skip massive grid rebuild!
                }
                UpdateDynamicDropdowns();
                RefreshSettingsGrid();
                InitializeGrid();
            };

            btnAddColumn.Click += (s, e) => {
                var nk = _newKeyTextBox.Text.Trim();
                if (!string.IsNullOrEmpty(nk) && !IsReservedKey(nk) && !_columns.Any(c => c.Key.Equals(nk, StringComparison.OrdinalIgnoreCase))) {
                    _columns.Add(new ColumnDefinition { Key = nk });
                    _newKeyTextBox.Text = string.Empty;
                    SaveSchema();
                    RefreshSettingsGrid();
                    UpdateDynamicDropdowns();
                    InitializeGrid();
                }
            };
            
            var btnMoveUp = new Button { Text = "Move Up" };
            var btnMoveDown = new Button { Text = "Move Down" };
            var btnDeleteCol = new Button { Text = "Delete Column" };
            
            btnMoveUp.Click += (s, e) => {
                if (_settingsGrid.SelectedItem is ColumnDefinition sel) {
                    int idx = _columns.IndexOf(sel);
                    if (idx > 0) {
                        _columns.RemoveAt(idx);
                        _columns.Insert(idx - 1, sel);
                        SaveSchema();
                        RefreshSettingsGrid();
                        if (sel != null) { int row = _settingsDataStore.IndexOf(sel); if (row >= 0) { _settingsGrid.SelectRow(row); } }
                        InitializeGrid();
                    }
                }
            };
            
            btnMoveDown.Click += (s, e) => {
                if (_settingsGrid.SelectedItem is ColumnDefinition sel) {
                    int idx = _columns.IndexOf(sel);
                    if (idx >= 0 && idx < _columns.Count - 1) {
                        _columns.RemoveAt(idx);
                        _columns.Insert(idx + 1, sel);
                        SaveSchema();
                        RefreshSettingsGrid();
                        if (sel != null) { int row = _settingsDataStore.IndexOf(sel); if (row >= 0) { _settingsGrid.SelectRow(row); } }
                        InitializeGrid();
                    }
                }
            };
            
            btnDeleteCol.Click += (s, e) => {
                if (_settingsGrid.SelectedItem is ColumnDefinition computedSel && computedSel.IsComputed) {
                    Eto.Forms.MessageBox.Show("Calculated '@' columns can't be deleted; untick 'Visible' to hide them.", "Delete Column", MessageBoxButtons.OK, MessageBoxType.Information);
                    return;
                }
                if (_settingsGrid.SelectedItem is ColumnDefinition sel) {
                    var result = Eto.Forms.MessageBox.Show(
                        $"Are you sure you want to delete the column '{sel.Key}'?\n\nThis will permanently remove this UserText key from all objects in the document.",
                        "Confirm Delete",
                        Eto.Forms.MessageBoxButtons.YesNo,
                        Eto.Forms.MessageBoxType.Warning);
                        
                    if (result == Eto.Forms.DialogResult.Yes) {
                        // One undo step; only objects that have the key are modified.
                        _store.DeleteKey(sel.Key);

                        _columns.Remove(sel);
                        SaveSchema();
                        RefreshSettingsGrid();
                        UpdateDynamicDropdowns();
                        InitializeGrid();
                    }
                }
            };

            _searchTimer = new Eto.Forms.UITimer { Interval = 1.0 };
            _searchTimer.Elapsed += (s, e) => 
            {
                _searchTimer.Stop();
                RefreshGrid();
            };

            _filterTextBox = new TextBox { PlaceholderText = "Search (e.g. timber OR steel, -phase 1, mat:wood)..." };
            _filterTextBox.TextChanged += (s, e) => 
            {
                _searchTimer.Stop();
                _searchTimer.Start();
            };
            
            _regexToggle = new ToggleButton { Text = ".*", ToolTip = "Enable Regular Expressions (Regex mode)" };
            _regexToggle.CheckedChanged += (s, e) => RefreshGrid();

            var btnRefresh = new Button { Text = "Reload Document" };
            btnRefresh.Click += (s, e) => LoadAllObjects();
            
            _hideTypeCheckbox = new CheckBox { Text = "Hide 'Type' Column", Checked = false };
            _hideTypeCheckbox.CheckedChanged += (s, e) => {
                if (_grid != null && _grid.Columns.Count > 1) 
                    _grid.Columns[1].Visible = !(_hideTypeCheckbox.Checked ?? false);
            };
            var btnExport = new Button { Text = "Export CSV" };
            btnExport.Click += (s, e) => ExportToCsv();
            
            var btnImport = new Button { Text = "Import CSV" };
            btnImport.Click += (s, e) => ImportFromCsv();

            _showSelectedOnlyCheckbox = new CheckBox { Text = "Show Selected", Checked = false };
            _showVisibleOnlyCheckbox = new CheckBox { Text = "Show Visible", Checked = true };
            _showVisibleOnlyCheckbox.CheckedChanged += (s, e) => RefreshGrid();
            _showSelectedOnlyCheckbox.CheckedChanged += (s, e) => RefreshGrid();
            
            _hideEmptyObjectsCheckbox = new CheckBox { Text = "Hide Empty", Checked = false };
            _hideEmptyObjectsCheckbox.CheckedChanged += (s, e) => RefreshGrid();
            
            _hideLockedCheckbox = new CheckBox { Text = "Hide Locked", Checked = true };
            _hideLockedCheckbox.CheckedChanged += (s, e) => RefreshGrid();

            _selectKeyDropDown = new DropDown();
            _selectValueDropDown = new DropDown();
            _syncSelectionCheckbox = new CheckBox { Text = "Select from Grid", Checked = true };
            
            var btnSelectData = new Button { Text = "Select" };
            var btnAddSelection = new Button { Text = "+ Add" };
            var btnRemoveSelection = new Button { Text = "- Remove" };

            _selectKeyDropDown.SelectedIndexChanged += (s, e) => 
            {
                if (_isUpdatingDropdowns) return;
                _selectValueDropDown.Items.Clear();
                var key = _selectKeyDropDown.SelectedKey;
                if (!string.IsNullOrEmpty(key)) 
                {
                    var vals = _rawObjects.Select(o => o.GetUserString(key)).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v);
                    _selectValueDropDown.Items.Add(new Eto.Forms.ListItem { Key = "", Text = "(Empty)" });
                    foreach (var v in vals) _selectValueDropDown.Items.Add(new Eto.Forms.ListItem { Key = v, Text = v });
                    if (_selectValueDropDown.Items.Count > 0) _selectValueDropDown.SelectedIndex = 0;
                }
            };
            
            void ExecuteSelection(bool add, bool remove)
            {
                var key = _selectKeyDropDown.SelectedKey;
                var val = _selectValueDropDown.SelectedKey;
                if (string.IsNullOrEmpty(key) || val == null) return;

                var doc = Doc;
                if (doc == null) return;

                var ids = _rawObjects.Where(o => (o.GetUserString(key) ?? "") == val).Select(o => o.ObjectId).ToList();

                _isUpdatingSelection = true;
                try
                {
                    if (!add && !remove) doc.Objects.UnselectAll();
                    SelectIds(ids, !remove);
                    doc.Views.Redraw();
                }
                finally { _isUpdatingSelection = false; }
                ScheduleStatsUpdate();
                
                if (_showSelectedOnlyCheckbox.Checked == true) 
                {
                    RefreshGrid();
                }
            }

            btnSelectData.Click += (s, e) => ExecuteSelection(false, false);
            btnAddSelection.Click += (s, e) => ExecuteSelection(true, false);
            btnRemoveSelection.Click += (s, e) => ExecuteSelection(false, true);


            Control getSeparator() 
            {
                var p = new Panel { Height = 1, BackgroundColor = Colors.Gray };
                var stack = new StackLayout { Orientation = Orientation.Vertical, Spacing = 0, Padding = new Padding(0, 8) };
                stack.Items.Add(new StackLayoutItem(p, true));
                return stack;
            }

            var viewLayout = new DynamicLayout { DefaultSpacing = new Size(5, 5), Padding = new Padding(10) };
            viewLayout.BeginVertical();
            viewLayout.AddRow(btnRefresh);
            viewLayout.EndVertical();
            viewLayout.AddRow(getSeparator());
            viewLayout.BeginVertical();
            var filterStack = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = { new StackLayoutItem(_filterTextBox, true), _regexToggle } };
            viewLayout.AddRow("Filter:", filterStack);
            var filterCheckboxesStack = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 15, Items = { _showSelectedOnlyCheckbox, _showVisibleOnlyCheckbox, _hideEmptyObjectsCheckbox, _hideLockedCheckbox } };
            viewLayout.AddRow("", filterCheckboxesStack);
            viewLayout.EndVertical();
            viewLayout.AddRow(getSeparator());
            viewLayout.BeginVertical();
            viewLayout.AddRow("Select By:", _selectKeyDropDown);
            viewLayout.AddRow("Value:", _selectValueDropDown);
            var selectButtonStack = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = { new StackLayoutItem(btnSelectData, true), new StackLayoutItem(btnAddSelection, true), new StackLayoutItem(btnRemoveSelection, true) } };
            viewLayout.AddRow("", selectButtonStack);
            viewLayout.AddRow("", _syncSelectionCheckbox);
            viewLayout.EndVertical();
            viewLayout.AddRow(getSeparator());
            viewLayout.BeginVertical();
            var groupStack = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = { new StackLayoutItem(_groupDropdown1, true), new StackLayoutItem(_groupDropdown2, true), new StackLayoutItem(_groupDropdown3, true) } };
            viewLayout.AddRow("Group By:", groupStack);
            viewLayout.AddRow("Sort By:", _sortByDropDown);
            viewLayout.EndVertical();
            viewLayout.BeginVertical();
            viewLayout.AddRow("3D Audit:", _auditColumnDropDown);
            viewLayout.EndVertical();
            viewLayout.AddRow(null);

            var batchLayout = new DynamicLayout { DefaultSpacing = new Size(5, 5), Padding = new Padding(10) };
            
            var titleFont = new Eto.Drawing.Font(SystemFonts.Default().Family, 11, Eto.Drawing.FontStyle.Bold);
            var subFont = new Eto.Drawing.Font(SystemFonts.Default().Family, 10);
            
            var title1 = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = {
                new Label { Text = "Batch Edit", Font = titleFont, VerticalAlignment = VerticalAlignment.Center },
                new Label { Text = "(Applies to all selected objects)", Font = subFont, VerticalAlignment = VerticalAlignment.Center }
            }};
            batchLayout.AddRow(title1);
            batchLayout.AddRow(new Panel { Height = 5 });
            
            batchLayout.BeginVertical();
            batchLayout.AddRow("Target Key:", _editColumnDropDown);
            batchLayout.AddRow("Value:", overrideValueContainer);
            batchLayout.AddRow("", btnApplyOverride);
            batchLayout.EndVertical();
            
            batchLayout.AddRow(new Panel { Height = 5 });
            batchLayout.AddRow(getSeparator());
            batchLayout.AddRow(new Panel { Height = 5 });
            
            var title2 = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = {
                new Label { Text = "Data Exchange", Font = titleFont, VerticalAlignment = VerticalAlignment.Center },
                new Label { Text = "(Import/Export data to excel)", Font = subFont, VerticalAlignment = VerticalAlignment.Center }
            }};
            batchLayout.AddRow(title2);
            batchLayout.AddRow(new Panel { Height = 5 });
            
            batchLayout.BeginVertical();
            batchLayout.AddRow("CSV Data:", new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = { btnExport, btnImport } });
            batchLayout.EndVertical();
            
            batchLayout.AddRow(new Panel { Height = 5 });
            batchLayout.AddRow(getSeparator());
            batchLayout.AddRow(new Panel { Height = 5 });
            
            var title3 = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = {
                new Label { Text = "User Interface", Font = titleFont, VerticalAlignment = VerticalAlignment.Center },
                new Label { Text = "(Optimise controls for vertical/horizontal layout)", Font = subFont, VerticalAlignment = VerticalAlignment.Center }
            }};
            batchLayout.AddRow(title3);
            batchLayout.AddRow(new Panel { Height = 5 });
            
            var btnToggleLayout = new Button { Text = "Switch Vertical/Horizontal UI" };
            batchLayout.BeginVertical();
            batchLayout.AddRow("Panel UI:", btnToggleLayout);
            batchLayout.EndVertical();
            batchLayout.AddRow(null);

            
            _showNameColumnCheckbox = new CheckBox { Text = "Show 'Name'", Checked = true };
            _showNameColumnCheckbox.CheckedChanged += (s, e) => { if (!_isBulkUpdating) InitializeGrid(); };
            
            _showTypeColumnCheckbox = new CheckBox { Text = "Show 'Type'", Checked = true };
            _showTypeColumnCheckbox.CheckedChanged += (s, e) => { if (!_isBulkUpdating) InitializeGrid(); };
            

            

            var settingsLayout = new DynamicLayout { DefaultSpacing = new Size(5, 5), Padding = new Padding(10) };
            
            Control footerControl = new Panel();
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var logoImg = Eto.Drawing.Bitmap.FromResource("RhinoUserTextDatabase.Resources.logo.png", asm);
                
                var logoView = new ImageView { Image = logoImg, Size = new Eto.Drawing.Size(108, 34) };
                
                var linkSite = new LinkButton { Text = "www.weareenzyme.com" };
                linkSite.Click += (s, e) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = "https://www.weareenzyme.com", UseShellExecute = true });
                
                var linkEmail = new LinkButton { Text = "digital@weareenzyme.com" };
                linkEmail.Click += (s, e) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = "mailto:digital@weareenzyme.com", UseShellExecute = true });
                
                var asmVersion = typeof(UserTextDatabasePanel).Assembly.GetName().Version;
                var lblVersion = new Label { Text = asmVersion == null ? "Beta" : $"v{asmVersion.Major}.{asmVersion.Minor}.{asmVersion.Build} Beta", TextColor = Eto.Drawing.Colors.Gray };
                
                var leftStack = new StackLayout { Orientation = Orientation.Vertical, Items = { logoView }, VerticalContentAlignment = VerticalAlignment.Center };
                var rightStack = new StackLayout { 
                    Orientation = Orientation.Vertical, 
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                    Spacing = 2,
                    Items = { linkSite, linkEmail, lblVersion }
                };
                
                var footerDyn = new DynamicLayout();
                footerDyn.AddRow(leftStack, null, rightStack);
                footerControl = footerDyn;
            }
            catch (System.Exception ex)
            {
                Rhino.RhinoApp.WriteLine($"Error loading branding: {ex.Message}");
            }

            var infoLayout = new DynamicLayout { DefaultSpacing = new Size(5, 5), Padding = new Padding(20) };
            
            var descFont = new Eto.Drawing.Font(SystemFonts.Default().Family, 11);
            
            var linkDocs = new LinkButton { Text = "📖 Read Documentation on GitHub" };
            linkDocs.Click += (s, e) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = "https://github.com/ENZYME-APD/UserTextDB-Public#readme", UseShellExecute = true });
            
            // Force strict left-alignment by embedding inside a stretched vertical stack layout.
            // Wrapping horizontal stacks enforce minimum bounding box for the titles, ensuring exact left placement.
            var contentStack = new StackLayout {
                Orientation = Orientation.Vertical,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Spacing = 5,
                Items = {
                    new StackLayout { Orientation = Orientation.Horizontal, Items = { new Label { Text = "About", Font = titleFont } } },
                    new Panel { Height = 5 },
                    new Label { Text = "UserText DB is an Excel-style database management tool for Rhino User Text. It allows you to quickly view, select, batch-edit, and organize object metadata using a dynamic spreadsheet interface.", Wrap = WrapMode.Word, Font = descFont, TextAlignment = TextAlignment.Left },
                    new Panel { Height = 5 },
                    new Label { Text = "It features a powerful search system (including Regex and Google-style search) as well as advanced database functions.", Wrap = WrapMode.Word, Font = descFont, TextAlignment = TextAlignment.Left },
                    new Panel { Height = 5 },
                    new Label { Text = "For a detailed explanation, examples, and cheat sheets, please check out our documentation.", Wrap = WrapMode.Word, Font = descFont, TextAlignment = TextAlignment.Left },
                    new Panel { Height = 5 },
                    new StackLayout { Orientation = Orientation.Horizontal, Items = { linkDocs } },
                    getSeparator(),
                    footerControl
                }
            };
            
            infoLayout.AddRow(contentStack);
            infoLayout.AddRow(null);

            UpdateDynamicDropdowns();

            _viewStatesDropDown = new DropDown();
            var btnLoadState = new Button { Text = "Load" };
            btnLoadState.Click += (s, e) => ApplyViewState();
            var btnDeleteState = new Button { Text = "Delete" };
            btnDeleteState.Click += (s, e) => DeleteViewState();
            
            _newStateNameTextBox = new TextBox { PlaceholderText = "New State Name..." };
            var btnSaveState = new Button { Text = "Save" };
            btnSaveState.Click += (s, e) => SaveViewState();

            settingsLayout.AddRow(new StackLayout { 
                Orientation = Orientation.Horizontal, Spacing = 5, 
                Items = { new Label { Text = "States:", VerticalAlignment = VerticalAlignment.Center }, new StackLayoutItem(_viewStatesDropDown, true), btnLoadState, btnDeleteState } 
            });
            
            settingsLayout.AddRow(new StackLayout { 
                Orientation = Orientation.Horizontal, Spacing = 5, 
                Items = { new Label { Text = "Save:  ", VerticalAlignment = VerticalAlignment.Center }, new StackLayoutItem(_newStateNameTextBox, true), btnSaveState } 
            });

            settingsLayout.AddRow(getSeparator());

            settingsLayout.AddRow(new StackLayout { 
                Orientation = Orientation.Horizontal, Spacing = 5, 
                Items = { new StackLayoutItem(_newKeyTextBox, true), btnAddColumn } 
            });
            
            var btnShowAllColumns = new Button { Text = "Show All" };
            var btnHideAllColumns = new Button { Text = "Hide All" };
            
            btnShowAllColumns.Click += (s, e) => {
                _isBulkUpdating = true;
                try {
                    if (_showNameColumnCheckbox.Checked != true) _showNameColumnCheckbox.Checked = true;
                    if (_showTypeColumnCheckbox.Checked != true) _showTypeColumnCheckbox.Checked = true;
                    foreach (var col in _columns) {
                        col.IsVisible = true;
                    }
                    SaveSchema();
                } finally {
                    _isBulkUpdating = false;
                }
                InitializeGrid();
                RefreshSettingsGrid();
                UpdateDynamicDropdowns();
            };
            
            btnHideAllColumns.Click += (s, e) => {
                _isBulkUpdating = true;
                try {
                    if (_showNameColumnCheckbox.Checked != false) _showNameColumnCheckbox.Checked = false;
                    if (_showTypeColumnCheckbox.Checked != false) _showTypeColumnCheckbox.Checked = false;
                    foreach (var col in _columns) {
                        col.IsVisible = false;
                    }
                    SaveSchema();
                } finally {
                    _isBulkUpdating = false;
                }
                InitializeGrid();
                RefreshSettingsGrid();
                UpdateDynamicDropdowns();
            };

            settingsLayout.AddRow(new StackLayout { 
                Orientation = Orientation.Horizontal, Spacing = 15, 
                Items = { _showNameColumnCheckbox, _showTypeColumnCheckbox } 
            });

            _settingsGrid.Height = 150;
            settingsLayout.AddRow(_settingsGrid);

            var btnRowLayout = new StackLayout { 
                Orientation = Orientation.Horizontal, 
                Spacing = 5, 
                Items = { 
                    new StackLayoutItem(btnShowAllColumns, true), 
                    new StackLayoutItem(btnHideAllColumns, true), 
                    new StackLayoutItem(btnMoveUp, true), 
                    new StackLayoutItem(btnMoveDown, true), 
                    new StackLayoutItem(btnDeleteCol, true) 
                } 
            };
            settingsLayout.AddRow(btnRowLayout);
            settingsLayout.AddRow(null);

            // Each tab scrolls on its own. Without this, the widest row of controls (e.g. the filter
            // checkboxes) set a minimum width for the whole panel, and in a narrow panel Rhino clipped
            // the grid and its scrollbars off the right edge (GitHub issue #1).
            Scrollable Scroll(Control content) => new Scrollable
            {
                Content = content,
                Border = BorderType.None,
                ExpandContentWidth = true,
                ExpandContentHeight = true
            };
            var tabs = new TabControl();
            tabs.Pages.Add(new TabPage { Text = "Group & Select", Content = Scroll(viewLayout) });
            tabs.Pages.Add(new TabPage { Text = "Batch Data", Content = Scroll(batchLayout) });
            tabs.Pages.Add(new TabPage { Text = "Grid Settings", Content = Scroll(settingsLayout) });
            tabs.Pages.Add(new TabPage { Text = "Info", Content = Scroll(infoLayout) });

            LoadViewStates();



            

            _gridContainer = new Panel();
            
            _statsLabel = new Label { Font = Eto.Drawing.SystemFonts.Default(10), TextColor = Eto.Drawing.Colors.Gray };
            var statsPanel = new Panel { Padding = new Padding(10, 5), Content = _statsLabel };
            
            // The grid always takes the remaining space and scrolls by itself.
            var bottomLayout = new TableLayout
            {
                Rows =
                {
                    new TableRow(statsPanel),
                    new TableRow(_gridContainer) { ScaleHeight = true }
                }
            };

            const int controlsPreferredSize = 360; // controls area, when there is room for it
            const int controlsComfortSize = 120;   // shrink to this before taking space from the grid
            const int controlsMinimumSize = 32;    // just the tab headers (very short panels)
            const int gridMinimumSize = 150;       // the grid keeps at least this much when possible

            var splitter = new Splitter
            {
                Orientation = Orientation.Vertical,
                FixedPanel = SplitterFixedPanel.Panel1,
                Panel1 = tabs,
                Panel2 = bottomLayout,
                Panel1MinimumSize = controlsMinimumSize,
                Position = controlsPreferredSize
            };

            // The controls give up space so the grid stays usable, and grow back to the size the user
            // chose when the panel gets bigger again. Priority, as the panel gets smaller:
            //   1. shrink the controls from their preferred size down to 120 px, grid keeps >= 150 px;
            //   2. in a very short panel (< 270 px) the grid wins: the controls shrink to just their
            //      tab headers (32 px) and the grid takes everything else (GitHub issue #1).
            // The user can still drag the divider to open the controls.
            int preferredSplit = controlsPreferredSize;
            bool clampingSplit = false;
            void FitSplitter()
            {
                int total = splitter.Orientation == Orientation.Vertical ? splitter.Height : splitter.Width;
                if (total <= 0) return;
                int target = Math.Min(preferredSplit, total - gridMinimumSize);
                if (target < controlsComfortSize)
                    target = Math.Max(controlsMinimumSize, Math.Min(controlsComfortSize, total - gridMinimumSize));
                if (target == splitter.Position) return;
                clampingSplit = true;
                try { splitter.Position = target; } finally { clampingSplit = false; }
            }
            splitter.PositionChanged += (s, e) => { if (!clampingSplit && splitter.Loaded) preferredSplit = splitter.Position; };
            splitter.SizeChanged += (s, e) => FitSplitter();
            splitter.LoadComplete += (s, e) => FitSplitter();

            btnToggleLayout.Click += (s, e) =>
            {
                splitter.Orientation = splitter.Orientation == Orientation.Vertical ? Orientation.Horizontal : Orientation.Vertical;
                preferredSplit = controlsPreferredSize;
                FitSplitter();
            };
            
            
            bool isUnlocked = RhinoUserTextDatabasePlugIn.Instance?.Settings.GetBool("BetaUnlocked", false) ?? false;
            DateTime expirationDate = new DateTime(2027, 1, 1);
            
            if (!isUnlocked && DateTime.Now > expirationDate)
            {
                var expLayout = new DynamicLayout { DefaultSpacing = new Size(10, 10), Padding = new Padding(20) };
                expLayout.BeginVertical();
                expLayout.AddRow(new Label { Text = "The Beta period for UserText DB has expired." });
                var passInput = new TextBox { PlaceholderText = "Enter unlock key" };
                var btnUnlock = new Button { Text = "Unlock" };
                
                btnUnlock.Click += (s, e) => {
                    var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(passInput.Text));
                    if (encoded == "ZW56eW1lMy4wLTIwMjc=") {
                        RhinoUserTextDatabasePlugIn.Instance?.Settings.SetBool("BetaUnlocked", true);
                        Content = splitter;
                    } else {
                        Eto.Forms.MessageBox.Show("Invalid unlock key.", "Error", MessageBoxButtons.OK, MessageBoxType.Error);
                    }
                };
                
                expLayout.AddRow(new StackLayout { Orientation = Orientation.Horizontal, Spacing = 5, Items = { passInput, btnUnlock } });
                expLayout.EndVertical();
                expLayout.AddRow(null);
                Content = expLayout;
            }
            else
            {
                Content = splitter;
            }


            Subscribe();
            LoadAllObjects();
        }

        // ---------- Document events ----------

        private void Subscribe()
        {
            if (_subscribed) return;
            _subscribed = true;
            RhinoDoc.AddRhinoObject += OnObjectChanged;
            RhinoDoc.DeleteRhinoObject += OnObjectChanged;
            RhinoDoc.UndeleteRhinoObject += OnObjectChanged;
            RhinoDoc.ReplaceRhinoObject += OnReplaceObject;
            RhinoDoc.ModifyObjectAttributes += OnModifyAttributes;
            RhinoDoc.SelectObjects += OnSelectionChanged;
            RhinoDoc.DeselectObjects += OnSelectionChanged;
            RhinoDoc.DeselectAllObjects += OnDeselectAll;
            RhinoDoc.LayerTableEvent += OnLayerTableEvent;
            RhinoDoc.EndOpenDocument += OnDocumentChanged;
            RhinoDoc.NewDocument += OnDocumentChanged;
            RhinoDoc.ActiveDocumentChanged += OnActiveDocumentChanged;
            RhinoDoc.CloseDocument += OnCloseDocument;
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;
            _subscribed = false;
            RhinoDoc.AddRhinoObject -= OnObjectChanged;
            RhinoDoc.DeleteRhinoObject -= OnObjectChanged;
            RhinoDoc.UndeleteRhinoObject -= OnObjectChanged;
            RhinoDoc.ReplaceRhinoObject -= OnReplaceObject;
            RhinoDoc.ModifyObjectAttributes -= OnModifyAttributes;
            RhinoDoc.SelectObjects -= OnSelectionChanged;
            RhinoDoc.DeselectObjects -= OnSelectionChanged;
            RhinoDoc.DeselectAllObjects -= OnDeselectAll;
            RhinoDoc.LayerTableEvent -= OnLayerTableEvent;
            RhinoDoc.EndOpenDocument -= OnDocumentChanged;
            RhinoDoc.NewDocument -= OnDocumentChanged;
            RhinoDoc.ActiveDocumentChanged -= OnActiveDocumentChanged;
            RhinoDoc.CloseDocument -= OnCloseDocument;
            if (_idleScheduled) { RhinoApp.Idle -= OnIdle; _idleScheduled = false; }
        }

        private bool IsOurDoc(RhinoDoc? doc) => doc != null && _store.IsSameDoc(doc);

        private void MarkDirty(Guid id)
        {
            _dirtyIds.Add(id);
            ScheduleIdle();
        }

        private void OnObjectChanged(object? sender, RhinoObjectEventArgs e)
        {
            if (_store.IsWriting || e.TheObject == null || !IsOurDoc(e.TheObject.Document)) return;
            MarkDirty(e.ObjectId);
        }

        private void OnReplaceObject(object? sender, RhinoReplaceObjectEventArgs e)
        {
            if (_store.IsWriting || !IsOurDoc(e.Document)) return;
            MarkDirty(e.ObjectId);
            // Geometry may have moved: the 3D Audit cache must be rebuilt.
            _conduit?.Invalidate();
        }

        private void OnModifyAttributes(object? sender, RhinoModifyObjectAttributesEventArgs e)
        {
            if (_store.IsWriting || e.RhinoObject == null || !IsOurDoc(e.Document)) return;
            MarkDirty(e.RhinoObject.Id);
        }

        private void OnLayerTableEvent(object? sender, Rhino.DocObjects.Tables.LayerTableEventArgs e)
        {
            if (!IsOurDoc(e.Document)) return;
            // Layer visibility / lock state feeds the "Show Visible" and "Hide Locked" filters,
            // and a renamed layer changes the @Layer column.
            _store.InvalidateComputed();
            _pendingGridRefresh = true;
            ScheduleIdle();
        }

        // Open, Import (merge) and New: reload everything.
        private void OnDocumentChanged(object? sender, EventArgs e)
        {
            _pendingReload = true;
            ScheduleIdle();
        }

        // Mac: switching windows. ProcessPendingChanges reloads only if the active doc really changed.
        private void OnActiveDocumentChanged(object? sender, DocumentEventArgs e)
        {
            ScheduleIdle();
        }

        private void OnCloseDocument(object? sender, DocumentEventArgs e)
        {
            if (!IsOurDoc(e.Document)) return;
            _pendingReload = true;
            ScheduleIdle();
        }

        private void ScheduleIdle()
        {
            if (_idleScheduled) return;
            _idleScheduled = true;
            RhinoApp.Idle += OnIdle;
        }

        private void OnIdle(object? sender, EventArgs e)
        {
            RhinoApp.Idle -= OnIdle;
            _idleScheduled = false;
            // While hidden, keep the queue and process it when the panel is shown again.
            if (!_isPanelVisible) return;
            ProcessPendingChanges();
        }

        /// <summary>Applies queued document changes to the store and refreshes the grid once.</summary>
        private void ProcessPendingChanges()
        {
            if (_pendingReload || (RhinoDoc.ActiveDoc != null && !_store.IsSameDoc(RhinoDoc.ActiveDoc)))
            {
                _pendingReload = false;
                _pendingGridRefresh = false;
                _dirtyIds.Clear();
                LoadAllObjects();
                return;
            }

            var doc = Doc;
            if (doc == null) { _dirtyIds.Clear(); return; }

            bool changed = _pendingGridRefresh;
            _pendingGridRefresh = false;
            var updatedRows = new List<ObjectRowModel>();
            foreach (var id in _dirtyIds)
            {
                var obj = doc.Objects.FindId(id);
                if (obj != null && !obj.IsDeleted && UserTextStore.IsSupported(obj))
                    updatedRows.Add(_store.AddOrUpdate(obj));
                else
                    _store.Remove(id);
                changed = true;
            }
            _dirtyIds.Clear();
            if (!changed) return;

            if (DiscoverColumns(updatedRows)) RebuildColumns();
            else RefreshGrid();
        }

        private static bool IsReservedKey(string key) =>
            key.Equals("Name", StringComparison.OrdinalIgnoreCase) || key.Equals("Type", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("ObjectId", StringComparison.OrdinalIgnoreCase) || ComputedColumns.IsComputed(key);

        /// <summary>Adds the calculated "@" columns (hidden) to the schema if they're missing.</summary>
        private void EnsureComputedColumns()
        {
            foreach (var key in ComputedColumns.All)
            {
                if (_columns.Any(c => c.Key == key)) continue;
                _columns.Add(new ColumnDefinition { Key = key, IsVisible = false, Aggregate = ComputedColumns.DefaultAggregate(key) });
            }
        }

        /// <summary>Adds a column for every key found on these rows that has no column yet.</summary>
        private bool DiscoverColumns(IEnumerable<ObjectRowModel> rows)
        {
            var existingKeys = new HashSet<string>(_columns.Select(c => c.Key), StringComparer.OrdinalIgnoreCase);
            bool added = false;
            foreach (var row in rows)
            {
                foreach (var key in row.Values.Keys)
                {
                    if (existingKeys.Add(key))
                    {
                        _columns.Add(new ColumnDefinition { Key = key, IsDropdown = false, Options = new List<string>() });
                        added = true;
                    }
                }
            }
            return added;
        }

        private void RebuildColumns()
        {
            UpdateDynamicDropdowns();
            RefreshSettingsGrid();
            InitializeGrid();
        }

        private List<Guid> GetRhinoSelectedIds()
        {
            var doc = Doc;
            if (doc == null) return new List<Guid>();
            return doc.Objects.GetSelectedObjects(false, false).Select(o => o.Id).ToList();
        }

        private void SelectIds(IEnumerable<Guid> ids, bool select)
        {
            var doc = Doc;
            if (doc == null) return;
            var list = ids as ICollection<Guid> ?? ids.ToList();
            if (list.Count > 0) doc.Objects.Select(list, select);
        }

        /// <summary>
        /// After values were written: regroup/refilter only when the edited key affects grouping,
        /// sorting or filtering; otherwise a cheap repaint is enough.
        /// </summary>
        private void AfterValuesChanged(string key)
        {
            bool structural =
                !string.IsNullOrWhiteSpace(_filterTextBox?.Text) ||
                (_hideEmptyObjectsCheckbox?.Checked ?? false) ||
                (_sortByDropDown?.SelectedKey == key) ||
                (_groupDropdown1?.SelectedKey == key) || (_groupDropdown2?.SelectedKey == key) || (_groupDropdown3?.SelectedKey == key);

            if (structural) RefreshGrid();
            else ReloadKeepingSelection();

            if (_conduit != null && _conduit.Enabled) Doc?.Views.Redraw();
        }

        private void SaveSchema()
        {
            var doc = Doc;
            if (doc == null) return;
            try {
                string json = JsonUtil.Serialize(_columns);
                doc.Strings.SetString("UserTextDB", "Schema", json);
            } catch { }
        }

        /// <summary>Replaces the column list with the one saved in the document (order, visibility, dropdowns).</summary>
        private void LoadSchema()
        {
            _columns = new List<ColumnDefinition>();
            var doc = Doc;
            if (doc == null) return;
            string json = doc.Strings.GetValue("UserTextDB", "Schema");
            if (string.IsNullOrEmpty(json)) return;
            try {
                var savedCols = JsonUtil.Deserialize<List<ColumnDefinition>>(json);
                if (savedCols == null) return;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var sc in savedCols)
                {
                    if (sc == null || string.IsNullOrWhiteSpace(sc.Key) || (IsReservedKey(sc.Key) && !ComputedColumns.IsComputed(sc.Key)) || !seen.Add(sc.Key)) continue;
                    sc.Aggregate ??= "";
                    sc.Options ??= new List<string>();
                    _columns.Add(sc);
                }
            } catch { }
        }

        private void LoadAllObjects()
        {
            _dirtyIds.Clear();
            _pendingReload = false;
            var doc = RhinoDoc.ActiveDoc;
            bool docChanged = !_store.IsSameDoc(doc);
            _store.Load(doc);

            if (_conduit != null)
            {
                _conduit.Doc = doc;
                _conduit.Invalidate();
            }

            // Columns are per document. Newly discovered keys are shown but not written into the
            // schema until the user changes column settings, so opening a file never marks it modified.
            if (docChanged || _columns.Count == 0) LoadSchema();
            DiscoverColumns(_rawObjects);
            EnsureComputedColumns();

            if (docChanged) LoadViewStates();
            RebuildColumns();
        }


        private void LoadViewStates()
        {
            if (_viewStatesDropDown == null) return;
            _viewStatesDropDown.Items.Clear();
            if (Doc == null) return;
            string json = Doc.Strings.GetValue("UserTextDB", "ViewStates");
            if (!string.IsNullOrEmpty(json))
            {
                try {
                    var states = JsonUtil.Deserialize<System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>>(json);
                    if (states != null)
                    {
                        foreach (var key in states.Keys) _viewStatesDropDown.Items.Add(key);
                    }
                } catch { }
            }
            if (_viewStatesDropDown.Items.Count > 0) _viewStatesDropDown.SelectedIndex = 0;
        }

        private void SaveViewState()
        {
            var name = _newStateNameTextBox?.Text?.Trim();
            if (string.IsNullOrEmpty(name) || Doc == null) return;
            
            var states = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>();
            string json = Doc.Strings.GetValue("UserTextDB", "ViewStates");
            if (!string.IsNullOrEmpty(json))
            {
                try { 
                    var deserialized = JsonUtil.Deserialize<System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>>(json);
                    if (deserialized != null) states = deserialized;
                } catch { }
            }
            
            var visibleKeys = _columns.Where(c => c.IsVisible).Select(c => c.Key).ToList();
            states[name] = visibleKeys;
            
            Doc.Strings.SetString("UserTextDB", "ViewStates", JsonUtil.Serialize(states));
            if (_newStateNameTextBox != null) _newStateNameTextBox.Text = "";
            LoadViewStates();
            _viewStatesDropDown.SelectedKey = name;
        }
        
        private void ApplyViewState()
        {
            if (_viewStatesDropDown == null || _viewStatesDropDown.SelectedIndex < 0 || Doc == null) return;
            var name = _viewStatesDropDown.SelectedKey;
            
            string json = Doc.Strings.GetValue("UserTextDB", "ViewStates");
            if (string.IsNullOrEmpty(json)) return;
            try {
                var states = JsonUtil.Deserialize<System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>>(json);
                if (states != null && states.ContainsKey(name))
                {
                    var keys = states[name];
                    foreach (var col in _columns) col.IsVisible = false;
                    
                    var newCols = new System.Collections.Generic.List<ColumnDefinition>();
                    foreach (var k in keys)
                    {
                        var match = _columns.FirstOrDefault(c => c.Key == k);
                        if (match != null)
                        {
                            match.IsVisible = true;
                            newCols.Add(match);
                        }
                    }
                    foreach (var col in _columns)
                    {
                        if (!newCols.Contains(col)) newCols.Add(col);
                    }
                    _columns = newCols;
                    
                    RefreshSettingsGrid();
                    UpdateDynamicDropdowns();
                    InitializeGrid();
                }
            } catch { }
        }
        
        private void DeleteViewState()
        {
            if (_viewStatesDropDown == null || _viewStatesDropDown.SelectedIndex < 0 || Doc == null) return;
            var name = _viewStatesDropDown.SelectedKey;
            
            string json = Doc.Strings.GetValue("UserTextDB", "ViewStates");
            if (string.IsNullOrEmpty(json)) return;
            try {
                var states = JsonUtil.Deserialize<System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>>(json);
                if (states != null && states.ContainsKey(name))
                {
                    states.Remove(name);
                    Doc.Strings.SetString("UserTextDB", "ViewStates", JsonUtil.Serialize(states));
                    LoadViewStates();
                }
            } catch { }
        }

        private System.Collections.Generic.IEnumerable<DatabaseTreeItem> GroupItems(System.Collections.Generic.IEnumerable<ObjectRowModel> items, System.Collections.Generic.List<string> keys, int keyIndex)
        {
            if (keyIndex >= keys.Count)
            {
                return items.Select(o => new DatabaseTreeItem(o));
            }
            
            string currentKey = keys[keyIndex];
            
            System.Collections.Generic.IEnumerable<System.Linq.IGrouping<string, ObjectRowModel>> groups;
            if (currentKey == "Type")
            {
                groups = items.GroupBy(o => o.ObjectType).OrderBy(g => g.Key, NumberUtil.NaturalComparer.Instance);
            }
            else
            {
                // Natural order ("Level 2" before "Level 10"); objects without a value go last.
                groups = items.GroupBy(o => o.GetUserString(currentKey)).OrderBy(g => g.Key, NumberUtil.NaturalComparer.Instance);
            }
            
            var result = new System.Collections.Generic.List<DatabaseTreeItem>();
            foreach (var g in groups)
            {
                string groupValue = string.IsNullOrEmpty(g.Key) ? "Unassigned" : g.Key;
                string title = $"{currentKey}: {groupValue}";
                var groupNode = new DatabaseTreeItem(title);
                var children = GroupItems(g, keys, keyIndex + 1);
                foreach (var c in children) groupNode.Children.Add(c);
                result.Add(groupNode);
            }
            return result;
        }

        private void OnSelectionChanged(object? sender, RhinoObjectSelectionEventArgs e)
        {
            if (!IsOurDoc(e.Document)) return;
            HandleSelectionChanged();
        }

        private void OnDeselectAll(object? sender, RhinoDeselectAllObjectsEventArgs e)
        {
            if (!IsOurDoc(e.Document)) return;
            HandleSelectionChanged();
        }

        private void HandleSelectionChanged()
        {
            bool showSelectedOnly = _showSelectedOnlyCheckbox?.Checked == true;
            if (!_isPanelVisible)
            {
                if (showSelectedOnly) { _pendingGridRefresh = true; ScheduleIdle(); }
                return;
            }

            ScheduleStatsUpdate();

            if (!_isUpdatingSelection && showSelectedOnly)
            {
                // Coalesced: Rhino can raise many selection events for one user action.
                _pendingGridRefresh = true;
                ScheduleIdle();
            }
        }

        private void ScheduleStatsUpdate()
        {
            if (_statsScheduled) return;
            _statsScheduled = true;
            Application.Instance.AsyncInvoke(() =>
            {
                _statsScheduled = false;
                UpdateStatsLabel();
            });
        }

        private void InitializeGrid()
        {
            if (_gridContainer.Content is TreeGridView oldGrid)
            {
                oldGrid.DataStore = null;
                oldGrid.KeyDown -= OnGridKeyDown;
                oldGrid.SelectionChanged -= OnGridSelectionChanged;
                oldGrid.CellEdited -= OnCellEdited;
            }
            
            _gridContainer.Content = null;

            _grid = new TreeGridView
            {
                ShowHeader = true,
                GridLines = GridLines.Both,
                AllowMultipleSelection = true,
                DataStore = _dataStore
            };

            _grid.KeyDown += OnGridKeyDown;
            _grid.SelectionChanged += OnGridSelectionChanged;
            _grid.CellEdited += OnCellEdited;

            if (_showNameColumnCheckbox.Checked == true)
            {
                _grid.Columns.Add(new GridColumn
                {
                    HeaderText = "Name",
                    DataCell = new TextBoxCell
                    {
                        Binding = Binding.Delegate<DatabaseTreeItem, string>(
                            r => r.Name,
                            (r, val) => ApplyCellEdit(r, NameKey, val))
                    },
                    Editable = true
                });
            }

            if (_showTypeColumnCheckbox.Checked == true)
            {
                _grid.Columns.Add(new GridColumn
                {
                    HeaderText = "Type",
                    DataCell = new TextBoxCell { Binding = Binding.Delegate<DatabaseTreeItem, string>(r => r.Type) },
                    Editable = false
                });
            }

            foreach (var colDef in _columns)
            {
                var columnKey = colDef.Key;
                
                if (colDef.IsDropdown && !colDef.IsComputed)
                {
                    var statusOptions = new List<string>(colDef.Options);
                    if (!statusOptions.Contains("")) statusOptions.Insert(0, "");

                    _grid.Columns.Add(new GridColumn
                    {
                        Visible = colDef.IsVisible,
                        HeaderText = columnKey,
                        DataCell = new ComboBoxCell
                        {
                            DataStore = statusOptions,
                            Binding = Binding.Delegate<DatabaseTreeItem, object>(
                                r => CellValue(r, colDef),
                                (r, val) => { if (val != null) ApplyCellEdit(r, columnKey, val.ToString()); }
                            )
                        },
                        Editable = true
                    });
                }
                else
                {
                    _grid.Columns.Add(new GridColumn
                    {
                        Visible = colDef.IsVisible,
                        HeaderText = columnKey,
                        DataCell = new TextBoxCell
                        {
                            Binding = Binding.Delegate<DatabaseTreeItem, string>(
                                r => CellValue(r, colDef),
                                (r, val) => ApplyCellEdit(r, columnKey, val)
                            )
                        },
                        Editable = !colDef.IsComputed
                    });
                }
            }

            _gridContainer.Content = _grid;
            RefreshGrid();
        }

        /// <summary>Group rows show the column's total (Σ, avg…) when one is set, otherwise the shared value or *VARIES*.</summary>
        private static string CellValue(DatabaseTreeItem row, ColumnDefinition column) =>
            row.IsGroup && !string.IsNullOrEmpty(column.Aggregate)
                ? row.GetAggregate(column.Key, column.Aggregate)
                : row.GetValue(column.Key);

        private const string NameKey = "Name";
        private string? _lastEditKey;
        private bool _lastEditNeedsReload;

        /// <summary>
        /// Writes one edited cell. The edit is applied to the edited row (or every object in an edited
        /// group) plus the other selected rows, or the Rhino selection when grid sync is off, all as a
        /// single undo step.
        /// </summary>
        private void ApplyCellEdit(DatabaseTreeItem item, string key, string? value)
        {
            var newValue = value ?? string.Empty;
            // A group cell left at *VARIES* means the user didn't change it.
            if (item.IsGroup && newValue == DatabaseTreeItem.Varies) return;
            // Calculated columns are read-only.
            if (ComputedColumns.IsComputed(key)) return;
            // A group cell committed unchanged (e.g. its "Σ 1.234" total) must not be written to every object.
            if (item.IsGroup)
            {
                var column = _columns.FirstOrDefault(c => c.Key == key);
                if (column != null && newValue == CellValue(item, column)) return;
            }
            // Renaming a group row would rename every object in it to the same name; not supported.
            if (item.IsGroup && key == NameKey) return;

            var targets = new List<ObjectRowModel>();
            item.CollectRows(targets);

            bool syncOff = _syncSelectionCheckbox != null && _syncSelectionCheckbox.Checked == false;
            var rhSelected = syncOff ? GetRhinoSelectedIds() : new List<Guid>();
            var selectedItems = _grid?.SelectedItems.OfType<DatabaseTreeItem>().ToList() ?? new List<DatabaseTreeItem>();

            if (syncOff && item.RowModel != null && rhSelected.Count > 1 && rhSelected.Contains(item.RowModel.ObjectId))
            {
                foreach (var id in rhSelected)
                {
                    var row = _store.Find(id);
                    if (row != null) targets.Add(row);
                }
            }
            else if (selectedItems.Count > 1 && selectedItems.Contains(item))
            {
                foreach (var selected in selectedItems)
                {
                    if (selected.IsGroup && key == NameKey) continue;
                    selected.CollectRows(targets);
                }
            }

            int changed = key == NameKey
                ? _store.SetName(targets, newValue, "UserTextDB: Rename objects")
                : _store.SetValue(targets, key, newValue, $"UserTextDB: Set '{key}'");
            if (changed > 0)
            {
                _lastEditKey = key;
                // The edited cell already shows its new value. Other rows only need repainting when
                // the edit reached beyond this row (multi-selection, Rhino selection, a group row),
                // or when group rows above it may now show a different value or *VARIES*.
                var ownRows = new List<ObjectRowModel>();
                item.CollectRows(ownRows);
                _lastEditNeedsReload = item.IsGroup || targets.Distinct().Count() > ownRows.Count || HasActiveGrouping();
            }
        }

        private void OnCellEdited(object? sender, GridViewCellEventArgs e)
        {
            _lastEditedColumn = e.Column;
            var key = _lastEditKey;
            bool needsReload = _lastEditNeedsReload;
            _lastEditKey = null;
            _lastEditNeedsReload = false;
            if (key == null) return;

            if (_conduit != null && _conduit.Enabled) Doc?.Views.Redraw();
            // A single-cell edit needs no reload: reloading clears the grid selection, which breaks
            // the Enter (edit) -> Enter (commit) -> arrows -> Enter keyboard workflow.
            if (!needsReload) return;
            // Deferred so the grid has finished its own edit cycle first.
            Application.Instance.AsyncInvoke(ReloadKeepingSelection);
        }

        private bool HasActiveGrouping() =>
            (_groupDropdown1?.SelectedIndex ?? 0) > 0 || (_groupDropdown2?.SelectedIndex ?? 0) > 0 || (_groupDropdown3?.SelectedIndex ?? 0) > 0;

        /// <summary>Repaints all rows, then restores the selected rows and keyboard focus.</summary>
        private void ReloadKeepingSelection()
        {
            var grid = _grid;
            if (grid == null) return;
            var selectedRows = grid.SelectedRows.ToList();

            grid.ReloadData();

            _isUpdatingSelection = true;
            try
            {
                foreach (var row in selectedRows) grid.SelectRow(row);
            }
            finally { _isUpdatingSelection = false; }
            grid.Focus();
        }

        // ---------- Filtering ----------

        private sealed class FilterTerm
        {
            public bool Exclude;
            public string? Column;   // lower-case column filter ("mat" in "mat:wood"), or null
            public string Text = ""; // matched case-insensitively
            public List<string> TargetKeys = new List<string>();
        }

        /// <summary>The search box parsed once per refresh instead of once per object.</summary>
        private sealed class FilterQuery
        {
            public bool IsEmpty = true;
            public System.Text.RegularExpressions.Regex? Regex;
            public bool InvalidRegex;
            public List<List<FilterTerm>> Blocks = new List<List<FilterTerm>>();
            public List<string> AllKeys = new List<string>();
        }

        private FilterQuery BuildFilter(string? filterText)
        {
            var q = new FilterQuery { AllKeys = _columns.Where(c => !c.IsComputed || c.IsVisible).Select(c => c.Key).ToList() };
            if (string.IsNullOrWhiteSpace(filterText)) return q;
            q.IsEmpty = false;

            if (_regexToggle != null && _regexToggle.Checked)
            {
                try
                {
                    q.Regex = new System.Text.RegularExpressions.Regex(filterText,
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(200));
                }
                catch { q.InvalidRegex = true; }
                return q;
            }

            foreach (var block in filterText.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string b = block.Trim();
                if (b.Length == 0) continue;
                var terms = new List<FilterTerm>();
                foreach (var t in b.Split(new[] { " OR ", " | " }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string term = t.Trim();
                    if (term.Length == 0) continue;
                    var ft = new FilterTerm();
                    if (term.StartsWith("-")) { ft.Exclude = true; term = term.Substring(1).Trim(); }
                    int colonIdx = term.IndexOf(':');
                    if (colonIdx > 0)
                    {
                        ft.Column = term.Substring(0, colonIdx).Trim().ToLowerInvariant();
                        term = term.Substring(colonIdx + 1).Trim();
                        var col = ft.Column;
                        ft.TargetKeys = q.AllKeys.Where(k => k.IndexOf(col, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    }
                    ft.Text = term;
                    terms.Add(ft);
                }
                if (terms.Count > 0) q.Blocks.Add(terms);
            }
            return q;
        }

        private static bool ContainsIgnoreCase(string? haystack, string needle) =>
            needle.Length == 0 || (haystack != null && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool MatchesFilter(ObjectRowModel o, FilterQuery q)
        {
            if (q.IsEmpty) return true;

            if (q.Regex != null || q.InvalidRegex)
            {
                if (q.Regex == null) return false; // invalid regex: show nothing, as before
                try
                {
                    if (q.Regex.IsMatch(o.ObjectName) || q.Regex.IsMatch(o.ObjectType)) return true;
                    foreach (var key in q.AllKeys)
                        if (q.Regex.IsMatch(o.GetUserString(key))) return true;
                }
                catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { }
                return false;
            }

            foreach (var block in q.Blocks)
            {
                bool blockMatched = false;
                foreach (var term in block)
                {
                    bool termMatched;
                    if (term.Column == null)
                    {
                        termMatched = ContainsIgnoreCase(o.ObjectName, term.Text) ||
                                      ContainsIgnoreCase(o.ObjectType, term.Text) ||
                                      q.AllKeys.Any(k => ContainsIgnoreCase(o.GetUserString(k), term.Text));
                    }
                    else if (term.Column == "name" && ContainsIgnoreCase(o.ObjectName, term.Text)) termMatched = true;
                    else if (term.Column == "type" && ContainsIgnoreCase(o.ObjectType, term.Text)) termMatched = true;
                    else termMatched = term.TargetKeys.Any(k => ContainsIgnoreCase(o.GetUserString(k), term.Text));

                    if (term.Exclude) termMatched = !termMatched;
                    if (termMatched) { blockMatched = true; break; }
                }
                if (!blockMatched) return false;
            }
            return true;
        }

        private void RefreshGrid()
        {
            if (_grid != null) _grid.DataStore = null;
            _dataStore.Clear();
            
            var doc = Doc;
            var query = BuildFilter(_filterTextBox?.Text);
            bool hideEmpty = _hideEmptyObjectsCheckbox?.Checked ?? false;
            bool hideLocked = _hideLockedCheckbox?.Checked ?? false;
            bool selectedOnly = _showSelectedOnlyCheckbox?.Checked ?? false;
            bool visibleOnly = _showVisibleOnlyCheckbox?.Checked ?? false;
            bool needsObject = selectedOnly || visibleOnly || hideLocked;

            // Layer state looked up once per layer, not once per object.
            var layerState = new Dictionary<int, (bool Visible, bool Locked)>();
            (bool Visible, bool Locked) GetLayerState(int index)
            {
                if (layerState.TryGetValue(index, out var st)) return st;
                var layer = (index >= 0 && doc != null && index < doc.Layers.Count) ? doc.Layers[index] : null;
                st = layer == null ? (true, false) : (layer.IsVisible, layer.IsLocked);
                layerState[index] = st;
                return st;
            }

            var filtered = new List<ObjectRowModel>();
            foreach (var o in _rawObjects)
            {
                if (hideEmpty && !o.HasAnyValue) continue;
                if (!MatchesFilter(o, query)) continue;

                if (needsObject)
                {
                    var rhObj = doc?.Objects.FindId(o.ObjectId);
                    if (rhObj == null) continue;
                    if (selectedOnly && rhObj.IsSelected(false) <= 0) continue;
                    if (visibleOnly || hideLocked)
                    {
                        var ls = GetLayerState(rhObj.Attributes.LayerIndex);
                        if (visibleOnly && (rhObj.IsHidden || !ls.Visible)) continue;
                        if (hideLocked && (rhObj.IsLocked || ls.Locked)) continue;
                    }
                }
                filtered.Add(o);
            }
            
            if (_conduit != null)
            {
                _conduit.TrackedObjects = filtered;
            }

            if (_sortByDropDown != null && _sortByDropDown.SelectedIndex > 0)
            {
                var sortKey = _sortByDropDown.SelectedKey;
                // Natural order: numbers as numbers, "Level 2" before "Level 10", empty values last.
                var natural = NumberUtil.NaturalComparer.Instance;
                if (sortKey == "Type") filtered = filtered.OrderBy(o => o.ObjectType, natural).ToList();
                else if (sortKey == "Name") filtered = filtered.OrderBy(o => o.ObjectName, natural).ToList();
                else filtered = filtered.OrderBy(o => o.GetUserString(sortKey ?? ""), natural).ToList();
            }

            var activeGroupKeys = new System.Collections.Generic.List<string>();
            if (_groupDropdown1 != null && _groupDropdown1.SelectedIndex > 0) activeGroupKeys.Add(_groupDropdown1.SelectedKey);
            if (_groupDropdown2 != null && _groupDropdown2.SelectedIndex > 0) activeGroupKeys.Add(_groupDropdown2.SelectedKey);
            if (_groupDropdown3 != null && _groupDropdown3.SelectedIndex > 0) activeGroupKeys.Add(_groupDropdown3.SelectedKey);
            
            activeGroupKeys = activeGroupKeys.Distinct().ToList();

            if (activeGroupKeys.Count == 0)
            {
                foreach (var o in filtered) _dataStore.Add(new DatabaseTreeItem(o));
            }
            else
            {
                var groupedItems = GroupItems(filtered, activeGroupKeys, 0);
                foreach (var g in groupedItems) _dataStore.Add(g);
            }
            
            if (_grid != null) _grid.DataStore = _dataStore;
            if (_conduit != null && _conduit.Enabled) doc?.Views.Redraw();

            _displayedObjectCount = filtered.Count;
            UpdateStatsLabel();
        }

        private void UpdateStatsLabel()
        {
            if (_statsLabel == null) return;
            
            int total = _store.Count;
            int displayed = _displayedObjectCount;
            
            int selected = 0;
            var doc = Doc;
            if (doc != null)
            {
                selected = doc.Objects.GetSelectedObjects(false, false).Count();
            }
            
            string searchText = _filterTextBox?.Text ?? "";
            
            string primaryText = string.IsNullOrWhiteSpace(searchText) 
                ? $"Showing {displayed:N0} / {total:N0} objects" 
                : $"Search: {displayed:N0} matches found";
                
            int visibleCols = _columns.Count(c => c.IsVisible) + (_showNameColumnCheckbox?.Checked == true ? 1 : 0) + (_showTypeColumnCheckbox?.Checked == true ? 1 : 0);
            int groupCount = _dataStore != null ? _dataStore.OfType<DatabaseTreeItem>().Count(i => i.IsGroup) : 0;
            
            var stats = new System.Collections.Generic.List<string>();
            stats.Add(primaryText);
            if (selected > 0) stats.Add($"{selected:N0} Selected");
            stats.Add($"{visibleCols} columns");
            if (groupCount > 0) stats.Add($"{groupCount:N0} groups");
            
            _statsLabel.Text = string.Join("   •   ", stats);
        }

        private void OnGridKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Keys.Enter && _grid.SelectedRow >= 0)
            {
                e.Handled = true;
                
                int colToEdit = _lastEditedColumn;
                
                // Fallback to the first editable column if the last edited column is invalid/hidden
                if (colToEdit < 0 || colToEdit >= _grid.Columns.Count || !_grid.Columns[colToEdit].Editable)
                {
                    colToEdit = 0;
                    for (int i = 0; i < _grid.Columns.Count; i++)
                    {
                        if (_grid.Columns[i].Editable)
                        {
                            colToEdit = i;
                            break;
                        }
                    }
                }
                
                _grid.BeginEdit(_grid.SelectedRow, colToEdit);
            }
        }
        
        private void OnGridSelectionChanged(object? sender, EventArgs e)
        {
            var doc = Doc;
            if (_isUpdatingSelection || doc == null || _grid == null || (_syncSelectionCheckbox != null && _syncSelectionCheckbox.Checked == false)) return;

            var rows = new List<ObjectRowModel>();
            foreach (var item in _grid.SelectedItems.OfType<DatabaseTreeItem>()) item.CollectRows(rows);

            _isUpdatingSelection = true;
            try
            {
                doc.Objects.UnselectAll();
                SelectIds(rows.Select(r => r.ObjectId).Distinct(), true);
                doc.Views.Redraw();
            }
            finally { _isUpdatingSelection = false; }
            UpdateStatsLabel();
        }

        // ---------- CSV ----------

        private void ExportToCsv()
        {
            var dialog = new Eto.Forms.SaveFileDialog { Filters = { new FileFilter("CSV Files", ".csv") } };
            if (dialog.ShowDialog(this) != DialogResult.Ok) return;

            // Excel opens a CSV with the list separator of the user's locale (";" in Spain) and only
            // detects UTF-8 when the file starts with a BOM.
            char sep = CsvUtil.ExcelSeparator();
            var keys = _columns.Where(c => c.IsVisible).Select(c => c.Key).ToList();
            try
            {
                using (var writer = new System.IO.StreamWriter(dialog.FileName, false, new System.Text.UTF8Encoding(true)))
                {
                    var headers = new List<string> { "ObjectId", "Name", "Type" };
                    headers.AddRange(keys);
                    writer.WriteLine(string.Join(sep.ToString(), headers.Select(h => CsvUtil.Escape(h, sep))));

                    foreach (var obj in _rawObjects)
                    {
                        var row = new List<string>
                        {
                            obj.ObjectId.ToString(),
                            CsvUtil.Escape(obj.ObjectName, sep),
                            CsvUtil.Escape(obj.ObjectType, sep)
                        };
                        // Stored text is exported as-is (formulas stay formulas); "@" columns export their calculated value.
                        foreach (var key in keys) row.Add(CsvUtil.Escape(ComputedColumns.IsComputed(key) ? obj.GetUserString(key) : obj.GetRawValue(key), sep));
                        writer.WriteLine(string.Join(sep.ToString(), row));
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not write the file:\n{ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxType.Error);
            }
        }

        /// <summary>
        /// Columns are matched by header name, not position, so a sheet whose columns were reordered
        /// in Excel imports correctly. An empty cell removes the key (same as clearing it in the grid).
        /// The whole import is one undo step.
        /// </summary>
        private void ImportFromCsv()
        {
            var dialog = new Eto.Forms.OpenFileDialog { Filters = { new FileFilter("CSV Files", ".csv") } };
            if (dialog.ShowDialog(this) != DialogResult.Ok) return;
            if (Doc == null) return;

            List<List<string>> table;
            try
            {
                var text = CsvUtil.ReadAllText(dialog.FileName);
                table = CsvUtil.Parse(text, CsvUtil.DetectSeparator(text));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not read the file:\n{ex.Message}", "Import Error", MessageBoxButtons.OK, MessageBoxType.Error);
                return;
            }
            if (table.Count == 0) return;

            var headers = table[0].Select(h => (h ?? "").Trim()).ToList();
            int idIndex = headers.FindIndex(h => h.Equals("ObjectId", StringComparison.OrdinalIgnoreCase));
            if (idIndex < 0) { MessageBox.Show("Invalid CSV format: Missing ObjectId column", "Import Error", MessageBoxButtons.OK); return; }
            int nameIndex = headers.FindIndex(h => h.Equals("Name", StringComparison.OrdinalIgnoreCase));

            // Every other non-empty header is a user text key ("Type" is read-only and ignored).
            var keyColumns = new List<(int Index, string Key)>();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = headers.Count - 1; i >= 0; i--) // last duplicate header wins
            {
                var h = headers[i];
                if (i == idIndex || i == nameIndex || h.Length == 0 || IsReservedKey(h)) continue;
                if (seenKeys.Add(h)) keyColumns.Insert(0, (i, h));
            }

            var changes = new List<(ObjectRowModel Row, Action<ObjectAttributes> Change)>();
            int unknownIds = 0;
            for (int r = 1; r < table.Count; r++)
            {
                var values = table[r];
                if (values.Count <= idIndex || !Guid.TryParse(values[idIndex].Trim(), out Guid id)) { if (values.Any(v => v.Length > 0)) unknownIds++; continue; }
                var row = _store.Find(id);
                if (row == null) { unknownIds++; continue; }

                var sets = new List<(string Key, string Value)>();
                var deletes = new List<string>();
                foreach (var (index, key) in keyColumns)
                {
                    // A row shorter than the header (Excel trims trailing empty cells) means empty values.
                    var v = index < values.Count ? values[index] : "";
                    if (v.Length == 0) { if (row.HasUserString(key)) deletes.Add(key); }
                    else if (row.GetRawValue(key) != v || !row.HasUserString(key)) sets.Add((key, v));
                }
                string? newName = null;
                if (nameIndex >= 0 && nameIndex < values.Count)
                {
                    var n = values[nameIndex];
                    // Unnamed objects export as "Unnamed"; don't turn that into a real name on import.
                    if (n != row.ObjectName && !(n == "Unnamed" && row.ObjectName == "Unnamed")) newName = n;
                }
                if (sets.Count == 0 && deletes.Count == 0 && newName == null) continue;

                changes.Add((row, attrs =>
                {
                    foreach (var k in deletes) attrs.DeleteUserString(k);
                    foreach (var (k, v) in sets) attrs.SetUserString(k, v);
                    if (newName != null) attrs.Name = newName;
                }));
            }

            int modified = _store.Apply(changes, "UserTextDB: Import CSV");

            var existing = new HashSet<string>(_columns.Select(c => c.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var (_, key) in keyColumns)
                if (existing.Add(key)) _columns.Add(new ColumnDefinition { Key = key });
            RebuildColumns();

            var msg = $"Updated {modified:N0} object(s).";
            if (unknownIds > 0) msg += $"\n{unknownIds:N0} row(s) were skipped because their ObjectId is not in this document.";
            MessageBox.Show(msg, "Import CSV", MessageBoxButtons.OK);
        }

        
        private void UpdateDynamicDropdowns()
        {
            _isUpdatingDropdowns = true;
            try {
            var visibleCols = _columns.Where(c => c.IsVisible).ToList();
            
            var prevEdit = _editColumnDropDown?.SelectedKey;
            if (_editColumnDropDown != null) {
                _editColumnDropDown.Items.Clear();
                _editColumnDropDown.Items.Add("--- Select Key ---");
                foreach (var c in visibleCols.Where(c => !c.IsComputed)) _editColumnDropDown.Items.Add(c.Key);
                var existingEdit = _editColumnDropDown.Items.FirstOrDefault(i => i.Text == prevEdit);
                if (existingEdit != null) _editColumnDropDown.SelectedKey = existingEdit.Key;
                else _editColumnDropDown.SelectedIndex = 0;
            }


            
            void populateGroup(DropDown dd) {
                var prev = dd?.SelectedKey;
                if (dd != null) {
                    dd.Items.Clear();
                    dd.Items.Add("None");
                    foreach (var c in visibleCols) dd.Items.Add(c.Key);
                    var existing = dd.Items.FirstOrDefault(i => i.Text == prev);
                    if (existing != null) dd.SelectedKey = existing.Key;
                    else if (dd.Items.Count > 0) dd.SelectedIndex = 0;
                }
            }
            populateGroup(_groupDropdown1);
            populateGroup(_groupDropdown2);
            populateGroup(_groupDropdown3);

            var prevAudit = _auditColumnDropDown?.SelectedKey;
            if (_auditColumnDropDown != null) {
                _auditColumnDropDown.Items.Clear();
                _auditColumnDropDown.Items.Add("None");
                if (_showNameColumnCheckbox?.Checked == true) _auditColumnDropDown.Items.Add("Name");
                if (_showTypeColumnCheckbox?.Checked == true) _auditColumnDropDown.Items.Add("Type");
                foreach (var c in visibleCols) _auditColumnDropDown.Items.Add(c.Key);
                var existingAudit = _auditColumnDropDown.Items.FirstOrDefault(i => i.Text == prevAudit);
                if (existingAudit != null) _auditColumnDropDown.SelectedKey = existingAudit.Key;
                else if (_auditColumnDropDown.Items.Count > 0) _auditColumnDropDown.SelectedIndex = 0;
            }

            var prevSort = _sortByDropDown?.SelectedKey;
            if (_sortByDropDown != null) {
                _sortByDropDown.Items.Clear();
                _sortByDropDown.Items.Add("None");
                _sortByDropDown.Items.Add("Name");
                _sortByDropDown.Items.Add("Type");
                foreach (var c in visibleCols) _sortByDropDown.Items.Add(c.Key);
                var existingSort = _sortByDropDown.Items.FirstOrDefault(i => i.Text == prevSort);
                if (existingSort != null) _sortByDropDown.SelectedKey = existingSort.Key;
                else if (_sortByDropDown.Items.Count > 0) _sortByDropDown.SelectedIndex = 0;
            }

            var prevSelKey = _selectKeyDropDown?.SelectedKey;
            if (_selectKeyDropDown != null)
            {
                _selectKeyDropDown.Items.Clear();
                foreach (var c in visibleCols) _selectKeyDropDown.Items.Add(c.Key);
                var existingSelKey = _selectKeyDropDown.Items.FirstOrDefault(i => i.Text == prevSelKey);
                if (existingSelKey != null) _selectKeyDropDown.SelectedKey = existingSelKey.Key;
                else if (_selectKeyDropDown.Items.Count > 0) _selectKeyDropDown.SelectedIndex = 0;
            }
            } finally { _isUpdatingDropdowns = false; }
        }

        private void RefreshSettingsGrid() {
            _settingsDataStore.Clear();
            foreach (var c in _columns) _settingsDataStore.Add(c);
            if (_settingsGrid != null) { _settingsGrid.DataStore = null; _settingsGrid.DataStore = _settingsDataStore; }
        }
        
        public void PanelShown(uint documentSerialNumber, ShowPanelReason reason) 
        { 
            _isPanelVisible = true;
            // The panel may have been closed (events removed) and reopened on the same instance.
            Subscribe();
            if (_store.Doc == null || !_store.IsSameDoc(RhinoDoc.ActiveDoc)) _pendingReload = true;
            ProcessPendingChanges();
        }
        
        public void PanelHidden(uint documentSerialNumber, ShowPanelReason reason) 
        { 
            _isPanelVisible = false;
        }

        public void PanelClosing(uint documentSerialNumber, bool documentIsClosing)
        {
            _isPanelVisible = false;
            Unsubscribe();
            _conduit.Enabled = false;
            if (_auditColumnDropDown != null && _auditColumnDropDown.SelectedIndex > 0)
            {
                _isUpdatingDropdowns = true;
                try { _auditColumnDropDown.SelectedIndex = 0; } finally { _isUpdatingDropdowns = false; }
            }
            
            var activeView = Doc?.Views.ActiveView ?? RhinoDoc.ActiveDoc?.Views.ActiveView;
            if (activeView != null && _savedDisplayMode != null)
            {
                activeView.ActiveViewport.DisplayMode = _savedDisplayMode;
                _savedDisplayMode = null;
            }
            Doc?.Views.Redraw();
        }
    }
}
