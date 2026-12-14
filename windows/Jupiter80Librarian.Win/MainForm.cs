// Windows Forms port of AppDelegate, ListWindowController and ListTabViewController.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Jupiter80Librarian.Core;

namespace Jupiter80Librarian.Win;

internal sealed class MainForm : Form
{
    private const string AppTitle = "Jupiter-80 Librarian";

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Padding = new Point(14, 4) };
    private readonly ListPanel _regsPanel = new(SvdSubType.Registration);
    private readonly ListPanel _livesPanel = new(SvdSubType.LiveSet);
    private readonly ListPanel _tonesPanel = new(SvdSubType.Tone);
    private readonly ToolStripMenuItem _recentMenu = new("Open &Recent");
    private readonly ToolStripStatusLabel _statusLabel = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };

    public MainForm()
    {
        Text = AppTitle;
        Icon = LoadAppIcon();
        StartPosition = FormStartPosition.WindowsDefaultLocation;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1020, 640);
        MinimumSize = new Size(700, 400);
        AllowDrop = true;
        KeyPreview = true;

        AddTab("Registrations", _regsPanel);
        AddTab("Live Sets", _livesPanel);
        AddTab("Tones", _tonesPanel);

        _livesPanel.NavigateRequested += Navigate;
        _tonesPanel.NavigateRequested += Navigate;
        _tabs.SelectedIndexChanged += (_, _) => CurrentPanel?.FocusList();

        var status = new StatusStrip();
        status.Items.Add(_statusLabel);

        Controls.Add(_tabs);
        Controls.Add(status);
        Controls.Add(BuildMenu());

        DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (var file in files) Program.OpenFile(file, this);
            }
        };

        LoadFile(null, null);
        RebuildRecentMenu();
        RecentFiles.Changed += RebuildRecentMenu;
        FormClosed += (_, _) => RecentFiles.Changed -= RebuildRecentMenu;
    }

    /// <summary>True once an SVD file is shown in this window.</summary>
    public bool HasLoadedFile { get; private set; }

    private ListPanel? CurrentPanel => _tabs.SelectedTab?.Controls.OfType<ListPanel>().FirstOrDefault();

    private void AddTab(string title, ListPanel panel)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        page.Controls.Add(panel);
        _tabs.TabPages.Add(page);
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip();

        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("&Open…", null, (_, _) => ShowOpenDialog()) { ShortcutKeys = Keys.Control | Keys.O });
        file.DropDownItems.Add(_recentMenu);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Close", null, (_, _) => Close()) { ShortcutKeys = Keys.Control | Keys.W });
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Application.Exit()));

        var view = new ToolStripMenuItem("&View");
        string[] tabNames = { "&Registrations", "&Live Sets", "&Tones" };
        for (int i = 0; i < tabNames.Length; i++)
        {
            int index = i;
            view.DropDownItems.Add(new ToolStripMenuItem(tabNames[i], null, (_, _) => _tabs.SelectedIndex = index)
            {
                ShortcutKeys = Keys.Control | (Keys.D1 + i),
            });
        }
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(new ToolStripMenuItem("&Filter by Name", null, (_, _) => CurrentPanel?.NameFilterBox?.Focus())
        {
            ShortcutKeys = Keys.Control | Keys.F,
        });

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(new ToolStripMenuItem("&About Jupiter-80 Librarian", null, (_, _) => ShowAbout()));

        menu.Items.AddRange(new ToolStripItem[] { file, view, help });
        MainMenuStrip = menu;
        return menu;
    }

    private void RebuildRecentMenu()
    {
        _recentMenu.DropDownItems.Clear();
        var recent = RecentFiles.Load();
        foreach (var path in recent)
        {
            var item = new ToolStripMenuItem(Path.GetFileName(path), null, (_, _) => Program.OpenFile(path, this)) { ToolTipText = path };
            _recentMenu.DropDownItems.Add(item);
        }

        if (recent.Count > 0)
        {
            _recentMenu.DropDownItems.Add(new ToolStripSeparator());
        }
        _recentMenu.DropDownItems.Add(new ToolStripMenuItem("Clear Menu", null, (_, _) => RecentFiles.Clear()) { Enabled = recent.Count > 0 });
    }

    private void ShowOpenDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Roland Jupiter-80/50 SVD file to open",
            Filter = "Jupiter-80/50 SVD files (*.svd)|*.svd|All files (*.*)|*.*",
            Multiselect = true,
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            foreach (var file in dialog.FileNames) Program.OpenFile(file, this);
        }
    }

    private void ShowAbout()
    {
        var version = Application.ProductVersion.Split('+')[0];
        MessageBox.Show(this,
            $"{AppTitle} {version}\n\n" +
            "Lists the Registrations, Live Sets and Tones in Roland Jupiter-80 and Jupiter-50 SVD files and shows how they depend on each other.\n\n" +
            "Windows port of the macOS app by Kim André Sand.\nhttps://github.com/kimsand/Jupiter80Librarian",
            $"About {AppTitle}", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public void LoadFile(SvdFile? file, string? path)
    {
        HasLoadedFile = file != null;
        Text = path == null ? AppTitle : $"{Path.GetFileName(path)} - {AppTitle}";

        _regsPanel.LoadFile(file);
        _livesPanel.LoadFile(file);
        _tonesPanel.LoadFile(file);

        _statusLabel.Text = file == null
            ? "Open a Jupiter-80 or Jupiter-50 SVD file (File > Open, or drag a file onto this window)."
            : $"{(file.FileFormat == SvdFileFormat.Jupiter50 ? "Jupiter-50" : "Jupiter-80")} file  ·  " +
              $"{file.NrOfRegs} Registrations  ·  {file.NrOfLives} Live Sets  ·  {file.NrOfTones} Tones";
    }

    private void Navigate(SvdType target)
    {
        var (panel, tabIndex) = target switch
        {
            SvdRegistration => (_regsPanel, 0),
            SvdLiveSet => (_livesPanel, 1),
            _ => (_tonesPanel, 2),
        };
        _tabs.SelectedIndex = tabIndex;
        panel.Reveal(target);
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            return null;
        }
    }
}
