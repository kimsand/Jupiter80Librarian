using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Jupiter80Librarian.Core;

namespace Jupiter80Librarian.Win;

internal static class Program
{
    private static readonly AppContext Context = new();

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Start with a blank window to show the UI before a file is loaded
        var first = new MainForm();
        Context.Add(first);
        first.Show();

        // Files passed on the command line (e.g. "Open with" or a file association)
        foreach (var path in args.Where(File.Exists))
        {
            OpenFile(path, first);
        }

        Application.Run(Context);
    }

    /// <summary>Opens a file, reusing the requesting window if it is still blank.</summary>
    public static void OpenFile(string path, MainForm? owner)
    {
        SvdFile file;
        try
        {
            file = SvdFile.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, $"Could not open \"{Path.GetFileName(path)}\":\n{ex.Message}", "Jupiter-80 Librarian",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            RecentFiles.Remove(path);
            return;
        }

        if (!file.IsFileValid)
        {
            MessageBox.Show(owner, $"\"{Path.GetFileName(path)}\" is not a valid Jupiter-80/50 SVD file.", "Jupiter-80 Librarian",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        MainForm window;
        var blank = owner != null && !owner.HasLoadedFile ? owner : Context.Windows.FirstOrDefault(w => !w.HasLoadedFile);
        if (blank != null)
        {
            window = blank;
        }
        else
        {
            window = new MainForm();
            if (owner != null)
            {
                window.StartPosition = FormStartPosition.Manual;
                window.Location = owner.Location + new System.Drawing.Size(30, 30);
            }
            Context.Add(window);
            window.Show();
        }

        window.LoadFile(file, path);
        window.Activate();
        RecentFiles.Add(path);
    }

    /// <summary>Keeps the application running until the last window is closed.</summary>
    private sealed class AppContext : ApplicationContext
    {
        private readonly List<MainForm> _windows = new();

        public IReadOnlyList<MainForm> Windows => _windows;

        public void Add(MainForm form)
        {
            _windows.Add(form);
            form.FormClosed += (_, _) =>
            {
                _windows.Remove(form);
                if (_windows.Count == 0) ExitThread();
            };
        }
    }
}

/// <summary>Most-recently-used file list stored in %APPDATA%\Jupiter80Librarian.</summary>
internal static class RecentFiles
{
    private const int MaxCount = 10;

    private static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jupiter80Librarian", "recent.txt");

    public static event Action? Changed;

    public static List<string> Load()
    {
        try
        {
            return File.Exists(StorePath)
                ? File.ReadAllLines(StorePath).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxCount).ToList()
                : new List<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new List<string>();
        }
    }

    public static void Add(string path) => Save(new[] { Path.GetFullPath(path) }.Concat(Load()));

    public static void Remove(string path) => Save(Load().Where(p => !string.Equals(p, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)));

    public static void Clear() => Save(Array.Empty<string>());

    private static void Save(IEnumerable<string> paths)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.WriteAllLines(StorePath, paths.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxCount));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The recent list is a convenience; ignore storage errors.
        }
        Changed?.Invoke();
    }
}
