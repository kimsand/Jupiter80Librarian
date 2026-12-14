// Windows Forms port of SuperListViewController and its Registrations/LiveSets/Tones subclasses.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Jupiter80Librarian.Core;

namespace Jupiter80Librarian.Win;

/// <summary>One tab: a filterable, sortable list of Registrations, Live Sets or Tones with its dependency panes.</summary>
internal sealed class ListPanel : UserControl
{
    private static readonly Color AcousticColor = Color.FromArgb(150, 60, 200);
    private static readonly Color BlueColor = Color.FromArgb(0, 110, 230);

    private readonly SvdSubType _subType;

    private readonly Panel _filterBar = new() { Dock = DockStyle.Top, Height = 30 };
    private readonly TextBox _goToBox = new() { PlaceholderText = "Go To" };
    private readonly List<TextBox?> _filterBoxes = new();
    private readonly DataGridView _grid = CreateGrid(multiSelect: true);
    private readonly FlowLayoutPanel _showBar = new() { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(4, 4, 4, 0), WrapContents = false };
    private readonly List<RadioButton> _showButtons = new();

    // Dependency panes (Live Sets and Tones tabs only)
    private readonly DependencyList? _regsList;
    private readonly DependencyList? _livesList;
    private readonly CheckBox? _indirectRegsCheckBox;

    private SvdFile? _file;
    private IReadOnlyList<ListColumn> _columns = Array.Empty<ListColumn>();
    private List<SvdType> _rows = new();
    private readonly HashSet<SvdType> _selected = new();
    private int _sortColumn = 0;
    private bool _sortAscending = true;
    private bool _suppressSelectionEvents;
    private bool _buildingColumns;

    /// <summary>Raised when the user double-clicks a sound in a dependency pane.</summary>
    public event Action<SvdType>? NavigateRequested;

    public ListPanel(SvdSubType subType)
    {
        _subType = subType;
        Dock = DockStyle.Fill;
        Padding = new Padding(6);

        // Main list
        _grid.CellValueNeeded += Grid_CellValueNeeded;
        _grid.CellFormatting += Grid_CellFormatting;
        _grid.ColumnHeaderMouseClick += Grid_ColumnHeaderMouseClick;
        _grid.SelectionChanged += Grid_SelectionChanged;
        _grid.ColumnWidthChanged += (_, _) => LayoutFilterBoxes();
        _grid.Scroll += (_, _) => LayoutFilterBoxes();
        _grid.SizeChanged += (_, _) => LayoutFilterBoxes();
        _grid.VisibleChanged += (_, _) => LayoutFilterBoxes();

        _goToBox.KeyDown += GoToBox_KeyDown;
        _filterBar.Controls.Add(_goToBox);

        // "Show:" segmented control
        _showBar.Controls.Add(new Label { Text = "Show:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        var filters = subType == SvdSubType.Registration
            ? new[] { DependencyFilter.All, DependencyFilter.Selected }
            : new[] { DependencyFilter.All, DependencyFilter.Selected, DependencyFilter.Used, DependencyFilter.Unused };
        foreach (var filter in filters)
        {
            var button = new RadioButton
            {
                Text = filter.ToString(),
                Tag = filter,
                Appearance = Appearance.Button,
                TextAlign = ContentAlignment.MiddleCenter,
                Width = 80,
                Height = 26,
                Margin = new Padding(0),
                Checked = filter == DependencyFilter.All,
            };
            button.CheckedChanged += (s, _) => { if (((RadioButton)s!).Checked) ApplyFilters(); };
            _showButtons.Add(button);
            _showBar.Controls.Add(button);
        }

        var mainArea = new Panel { Dock = DockStyle.Fill };
        mainArea.Controls.Add(_grid);
        mainArea.Controls.Add(_filterBar);
        mainArea.Controls.Add(_showBar);

        if (subType == SvdSubType.Registration)
        {
            Controls.Add(mainArea);
            return;
        }

        // Dependency side panel
        var side = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(6, 0, 0, 0) };
        side.Controls.Add(new Label
        {
            Text = subType == SvdSubType.LiveSet ? "Selected Live Sets used by:" : "Selected Tones used by:",
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 6),
        });
        side.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        if (subType == SvdSubType.Tone)
        {
            _livesList = new DependencyList("Live Set Name");
            _livesList.ItemActivated += t => NavigateRequested?.Invoke(t);
            side.Controls.Add(_livesList.Grid);
            side.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        }

        _regsList = new DependencyList("Registration Name");
        _regsList.ItemActivated += t => NavigateRequested?.Invoke(t);
        side.Controls.Add(_regsList.Grid);
        side.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        if (subType == SvdSubType.Tone)
        {
            _indirectRegsCheckBox = new CheckBox
            {
                Text = "Show Registrations using Tones indirectly through a Live Set",
                AutoSize = true,
                MaximumSize = new Size(260, 0),
                Padding = new Padding(0, 4, 0, 4),
            };
            _indirectRegsCheckBox.CheckedChanged += (_, _) => UpdateDependencies();
            side.Controls.Add(_indirectRegsCheckBox);
            side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel2,
        };
        split.Panel1.Controls.Add(mainArea);
        split.Panel2.Controls.Add(side);
        Controls.Add(split);

        // Size the side panel once the control has a real size
        HandleCreated += (_, _) => BeginInvoke(() =>
        {
            int sideWidth = LogicalToDeviceUnits(280);
            if (split.Width > sideWidth + 200)
            {
                split.SplitterDistance = split.Width - sideWidth;
            }
        });
    }

    public SvdSubType SubType => _subType;

    public TextBox? NameFilterBox => _filterBoxes.Count > 1 ? _filterBoxes[1] : null;

    // MARK: - Loading

    public void LoadFile(SvdFile? file)
    {
        _file = file;
        _selected.Clear();
        _sortColumn = 0;
        _sortAscending = true;

        _columns = ListLogic.ColumnsFor(_subType, file?.FileFormat ?? SvdFileFormat.Jupiter80);
        BuildColumns();
        _showButtons[0].Checked = true;
        ApplyFilters();
    }

    private void BuildColumns()
    {
        // Adding columns resizes the others (Fill mode), which fires layout events while
        // the grid and the filter box list are out of step. Lay out once at the end instead.
        _buildingColumns = true;
        try
        {
            BuildColumnsCore();
        }
        finally
        {
            _buildingColumns = false;
        }

        UpdateSortGlyph();
        LayoutFilterBoxes();
    }

    private void BuildColumnsCore()
    {
        _grid.Columns.Clear();
        foreach (var box in _filterBoxes)
        {
            if (box != null)
            {
                _filterBar.Controls.Remove(box);
                box.Dispose();
            }
        }
        _filterBoxes.Clear();

        foreach (var column in _columns)
        {
            var gridColumn = new DataGridViewTextBoxColumn
            {
                HeaderText = column.Header,
                SortMode = DataGridViewColumnSortMode.Programmatic,
                MinimumWidth = column.IsOrder ? 50 : 80,
            };

            if (column.IsOrder)
            {
                gridColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                gridColumn.Width = LogicalToDeviceUnits(column.Width);
                gridColumn.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            }
            else
            {
                gridColumn.FillWeight = column.Width;
            }

            _grid.Columns.Add(gridColumn);

            if (column.IsFilterable)
            {
                var box = new TextBox { PlaceholderText = "Filter" };
                box.TextChanged += (_, _) => ApplyFilters();
                box.KeyDown += FilterBox_KeyDown;
                _filterBar.Controls.Add(box);
                _filterBoxes.Add(box);
            }
            else
            {
                _filterBoxes.Add(null);
            }
        }
    }

    /// <summary>Positions the "Go To" and filter boxes above the columns they belong to.</summary>
    private void LayoutFilterBoxes()
    {
        // Skip while columns are being rebuilt, and while hidden (e.g. a background tab):
        // VisibleChanged lays the boxes out when the grid is shown.
        if (_buildingColumns || !_grid.Visible || _grid.Columns.Count == 0) return;
        if (_grid.Columns.Count != _columns.Count || _filterBoxes.Count != _columns.Count) return;

        _filterBar.Height = _goToBox.PreferredHeight + LogicalToDeviceUnits(8);

        for (int i = 0; i < _grid.Columns.Count; i++)
        {
            Control? box = _columns[i].IsOrder ? _goToBox : _filterBoxes[i];
            if (box == null) continue;

            var rect = _grid.GetColumnDisplayRectangle(i, cutOverflow: false);
            box.Visible = rect.Width > 0;
            box.SetBounds(_grid.Left + rect.Left + 1, LogicalToDeviceUnits(3), Math.Max(20, rect.Width - 3), box.Height);
        }
    }

    // MARK: - Filtering & sorting

    private DependencyFilter CurrentDependencyFilter =>
        (DependencyFilter)(_showButtons.FirstOrDefault(b => b.Checked)?.Tag ?? DependencyFilter.All);

    private void ApplyFilters()
    {
        if (_file == null)
        {
            _rows = new List<SvdType>();
        }
        else
        {
            var filterTexts = _filterBoxes.Select(b => b?.Text).ToList();
            var filtered = ListLogic.Filter(ListLogic.AllOfType(_file, _subType), _columns, filterTexts, CurrentDependencyFilter, _selected);
            _rows = ListLogic.Sort(filtered, _columns[_sortColumn], _sortAscending);
        }

        ReloadGrid();
    }

    private void ReloadGrid()
    {
        _suppressSelectionEvents = true;
        try
        {
            _grid.RowCount = 0;
            _grid.RowCount = _rows.Count;
            _grid.ClearSelection();

            // Keep the selection when updating the list
            var selectedIndices = Enumerable.Range(0, _rows.Count).Where(i => _selected.Contains(_rows[i])).ToList();
            if (selectedIndices.Count > 0)
            {
                _grid.CurrentCell = _grid.Rows[selectedIndices[0]].Cells[0];
                foreach (int i in selectedIndices)
                {
                    _grid.Rows[i].Selected = true;
                }
            }
        }
        finally
        {
            _suppressSelectionEvents = false;
        }

        _grid.Invalidate();
        UpdateDependencies();
    }

    private void Grid_ColumnHeaderMouseClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (_sortColumn == e.ColumnIndex)
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = e.ColumnIndex;
            _sortAscending = true;
        }

        UpdateSortGlyph();
        _rows = ListLogic.Sort(_rows, _columns[_sortColumn], _sortAscending);
        ReloadGrid();
    }

    private void UpdateSortGlyph()
    {
        for (int i = 0; i < _grid.Columns.Count; i++)
        {
            _grid.Columns[i].HeaderCell.SortGlyphDirection = i == _sortColumn
                ? (_sortAscending ? SortOrder.Ascending : SortOrder.Descending)
                : SortOrder.None;
        }
    }

    private void FilterBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && sender is TextBox box)
        {
            box.Clear();
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode is Keys.Enter or Keys.Down)
        {
            _grid.Focus();
            e.SuppressKeyPress = true;
        }
    }

    private void GoToBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter) return;
        e.SuppressKeyPress = true;

        if (int.TryParse(_goToBox.Text.Trim(), out int orderNr))
        {
            ScrollToOrderNr(orderNr);
        }
    }

    private void ScrollToOrderNr(int orderNr)
    {
        int index = _rows.FindIndex(r => r.OrderNr == orderNr);
        if (index >= 0)
        {
            _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, index - 1);
        }
        else
        {
            System.Media.SystemSounds.Beep.Play();
        }
    }

    // MARK: - Selection & dependencies

    private void Grid_SelectionChanged(object? sender, EventArgs e)
    {
        if (_suppressSelectionEvents) return;

        // Only visible rows change selection state; selections hidden by a filter are kept.
        var selectedIndices = new HashSet<int>(_grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index));
        for (int i = 0; i < _rows.Count; i++)
        {
            if (selectedIndices.Contains(i))
            {
                _selected.Add(_rows[i]);
            }
            else
            {
                _selected.Remove(_rows[i]);
            }
        }

        UpdateDependencies();
    }

    private IEnumerable<SvdType> VisibleSelection => _rows.Where(_selected.Contains);

    private void UpdateDependencies()
    {
        if (_regsList == null) return;

        switch (_subType)
        {
            case SvdSubType.LiveSet:
                _regsList.SetItems(ListLogic.RegistrationsUsingLiveSets(VisibleSelection.Cast<SvdLiveSet>()));
                break;
            case SvdSubType.Tone:
                var tones = VisibleSelection.Cast<SvdTone>().ToList();
                _livesList!.SetItems(ListLogic.LiveSetsUsingTones(tones));
                _regsList.SetItems(ListLogic.RegistrationsUsingTones(tones, _indirectRegsCheckBox!.Checked));
                break;
        }
    }

    /// <summary>Selects and scrolls to a sound, clearing filters that hide it.</summary>
    public void Reveal(SvdType item)
    {
        if (!_rows.Contains(item))
        {
            foreach (var box in _filterBoxes) box?.Clear();
            _showButtons[0].Checked = true;
            ApplyFilters();
        }

        _selected.Clear();
        _selected.Add(item);
        ReloadGrid();

        int index = _rows.IndexOf(item);
        if (index >= 0)
        {
            _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, index - 2);
        }
        _grid.Focus();
    }

    public void FocusList() => _grid.Focus();

    // MARK: - Cell rendering

    private void Grid_CellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex < _rows.Count && e.ColumnIndex < _columns.Count)
        {
            e.Value = _columns[e.ColumnIndex].Value(_rows[e.RowIndex]);
        }
    }

    private void Grid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex >= _rows.Count || e.ColumnIndex >= _columns.Count || e.CellStyle == null) return;

        var color = ColorFor(_columns[e.ColumnIndex].Style(_rows[e.RowIndex]));
        e.CellStyle.ForeColor = color;
        e.CellStyle.SelectionForeColor = SystemColors.HighlightText;
    }

    private static Color ColorFor(CellStyle style) => style switch
    {
        CellStyle.Dimmed => SystemColors.GrayText,
        CellStyle.Acoustic => AcousticColor,
        CellStyle.DrumSet or CellStyle.Oscillator => BlueColor,
        _ => SystemColors.ControlText,
    };

    internal static DataGridView CreateGrid(bool multiSelect)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            VirtualMode = true,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AllowUserToOrderColumns = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = multiSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = SystemColors.Window,
            BorderStyle = BorderStyle.FixedSingle,
            CellBorderStyle = DataGridViewCellBorderStyle.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            StandardTab = true,
        };
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(245, 246, 248);
        return grid;
    }
}

/// <summary>A small Order/Name list used for the "used by" dependency panes.</summary>
internal sealed class DependencyList
{
    private List<SvdType> _items = new();
    private int _sortColumn;
    private bool _sortAscending = true;

    public DependencyList(string nameHeader)
    {
        Grid = ListPanel.CreateGrid(multiSelect: true);
        Grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Order",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            Width = 60,
            SortMode = DataGridViewColumnSortMode.Programmatic,
            DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
        });
        Grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = nameHeader, SortMode = DataGridViewColumnSortMode.Programmatic });
        Grid.Columns[0].HeaderCell.SortGlyphDirection = SortOrder.Ascending;

        Grid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex >= _items.Count) return;
            e.Value = e.ColumnIndex == 0 ? _items[e.RowIndex].OrderNr.ToString() : _items[e.RowIndex].Name;
        };
        Grid.ColumnHeaderMouseClick += (_, e) =>
        {
            _sortAscending = _sortColumn != e.ColumnIndex || !_sortAscending;
            _sortColumn = e.ColumnIndex;
            for (int i = 0; i < Grid.Columns.Count; i++)
            {
                Grid.Columns[i].HeaderCell.SortGlyphDirection = i == _sortColumn
                    ? (_sortAscending ? SortOrder.Ascending : SortOrder.Descending)
                    : SortOrder.None;
            }
            SetItems(_items);
        };
        Grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < _items.Count) ItemActivated?.Invoke(_items[e.RowIndex]);
        };
        Grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && Grid.CurrentCell != null && Grid.CurrentCell.RowIndex < _items.Count)
            {
                ItemActivated?.Invoke(_items[Grid.CurrentCell.RowIndex]);
                e.SuppressKeyPress = true;
            }
        };
    }

    public DataGridView Grid { get; }

    public event Action<SvdType>? ItemActivated;

    public void SetItems(IEnumerable<SvdType> items)
    {
        var column = _sortColumn == 0
            ? new ListColumn("Order", 0, true, t => t.OrderNr.ToString(), _ => CellStyle.Normal)
            : new ListColumn("Name", 0, false, t => t.Name, _ => CellStyle.Normal);
        _items = ListLogic.Sort(items, column, _sortAscending);

        Grid.RowCount = 0;
        Grid.RowCount = _items.Count;
        Grid.ClearSelection();
        Grid.Invalidate();
    }
}
