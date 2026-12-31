using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MickCasa.App;

public partial class SettingsWindow : Window
{
    private readonly ObservableCollection<string> paths;

    public SettingsWindow(IEnumerable<string> roots, string thumbnailSize, bool codeTrace)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SettingsWindow");
        try
        {
            paths = new ObservableCollection<string>(roots);
            InitializeComponent();
            FullBuild.Text = App.ReleaseIdentifier;
            TrackedFolders.ItemsSource = paths;
            ThumbnailSize.SelectedIndex = thumbnailSize switch { "Small" => 0, "Large" => 2, _ => 1 };
            CodeTraceToggle.IsChecked = codeTrace;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    internal string[] Roots
    {
        get
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_Roots");
            try
            {
                return paths.ToArray();
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }
    internal string SelectedThumbnailSize
    {
        get
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_SelectedThumbnailSize");
            try
            {
                return (string)((ComboBoxItem)ThumbnailSize.SelectedItem).Content;
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }
    internal bool CodeTraceEnabled
    {
        get
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_CodeTraceEnabled");
            try
            {
                return CodeTraceToggle.IsChecked == true;
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }

    private void AddFolders(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("AddFolders");
        try
        {
            var picker = new OpenFolderDialog { Title = "Add folders to track", Multiselect = true };
            if (TrackedFolders.SelectedItem is string current && Directory.Exists(current))
                picker.InitialDirectory = current;
            if (picker.ShowDialog(this) != true) return;

            foreach (string path in picker.FolderNames.Select(Path.TrimEndingDirectorySeparator))
            {
                if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase))
                    paths.Add(path);
                TrackedFolders.SelectedItem = paths.First(item => StringComparer.OrdinalIgnoreCase.Equals(item, path));
                TrackedFolders.ScrollIntoView(TrackedFolders.SelectedItem);
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void RemoveFolders(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("RemoveFolders");
        try
        {
            foreach (string path in TrackedFolders.SelectedItems.Cast<string>().ToArray())
                paths.Remove(path);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void UpdateRemoveButton(object sender, SelectionChangedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("UpdateRemoveButton");
        try
        {
            RemoveButton.IsEnabled = TrackedFolders.SelectedItems.Count > 0;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SaveSettings");
        try
        {
            DialogResult = true;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
}
