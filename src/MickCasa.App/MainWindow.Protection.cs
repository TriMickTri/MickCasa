using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MickCasa.Catalog;

namespace MickCasa.App;

public partial class MainWindow
{
    private readonly ObservableCollection<FolderEntry> publicFolders = [];
    private readonly ObservableCollection<FolderEntry> protectedFolders = [];
    private FolderProtection? protection;
    private bool protectedUnlocked;

    private bool IsProtected(string path) =>
        protection?.Paths.Any(folder => ContainsPath(folder, path)) == true;

    private bool CanView(FolderEntry folder) => protectedUnlocked || !IsProtected(folder.Path);

    private ObservableCollection<FolderEntry> DisplaySiblings(FolderEntry folder)
    {
        if (folder.Parent is { } parent && IsProtected(parent.Path) == IsProtected(folder.Path))
            return parent.Children;
        return IsProtected(folder.Path) ? protectedFolders : publicFolders;
    }

    private void RefreshProtectionControls()
    {
        ProtectionLockButton.Content = protectedUnlocked ? "Lock" : "Unlock…";
        ProtectionLockButton.IsEnabled = !closing && protection is not null && protection.Paths.Length > 0;
        bool selectedProtected = selectedFolder is { } selection && IsProtected(selection.Path);
        ProtectFolderButton.Content = selectedProtected ? "Unprotect selected…" : "Protect selected…";
        ProtectFolderButton.IsEnabled = !closing && selectedFolder is { } folder &&
            (!selectedProtected || (protectedUnlocked && protection!.Paths.Contains(folder.Path, PathComparer)));
        ProtectedFolderList.Visibility = protectedUnlocked ? Visibility.Visible : Visibility.Collapsed;
        ProtectedFolderList.ItemsSource = protectedUnlocked ? protectedFolders : null;
    }

    private void ToggleProtectionLock(object sender, RoutedEventArgs e)
    {
        using var trace = CodeTrace.Enter();
        if (protectedUnlocked)
        {
            LockProtectedFolders();
            return;
        }
        if (protection is null || !AskForPassword(protection)) return;
        protectedUnlocked = true;
        RefreshTagChoices();
        RefreshProtectionControls();
        if (protectedFolders.Count > 0) SelectEntry(protectedFolders[0]);
    }

    private void ManageSelectedProtection(object sender, RoutedEventArgs e)
    {
        using var trace = CodeTrace.Enter();
        if (selectedFolder is not { } folder) return;
        var current = protection;
        bool remove = current?.Paths.Contains(folder.Path, PathComparer) == true;
        if (IsProtected(folder.Path) && !remove) return;
        try
        {
            if (current is null)
            {
                string? password = PromptPassword(create: true);
                if (password is null) return;
                current = FolderProtection.Create(password);
            }
            else if (!protectedUnlocked && !AskForPassword(current)) return;

            var updated = current with
            {
                Paths = remove ? current.Paths.Where(path => !PathComparer.Equals(path, folder.Path)).ToArray()
                    : [.. current.Paths, folder.Path]
            };
            updated.Save(CatalogDirectory, PortableDirectory);
            protection = updated;
            changingFolders = true;
            try
            {
                publicFolders.Clear();
                protectedFolders.Clear();
                foreach (var entries in folderEntries.Values)
                    foreach (var entry in entries.Values)
                    {
                        entry.Children.Clear();
                        entry.IsInFolderTree = false;
                    }
                foreach (var entries in folderEntries.Values)
                    foreach (var entry in entries.Values.Where(folder => folder.Photos.Count > 0))
                        RevealMediaFolder(entry);
            }
            finally { changingFolders = false; }
            LockProtectedFolders();
            if (remove && CanView(folder)) SelectEntry(folder);
            Status.Text = remove ? "Folder protection removed." : "Folder protected.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            trace?.Fail(error);
            Report("Could not save folder protection", error);
        }
    }

    private void LockProtectedFolders()
    {
        using var trace = CodeTrace.Enter();
        protectedUnlocked = false;
        if (Viewer.Visibility == Visibility.Visible) ClosePhoto(this, new RoutedEventArgs());
        if (selectedFolder is { } selected && (IsProtected(selected.Path) || !selected.IsInFolderTree))
        {
            ClearFolderSelection();
            if (publicFolders.Count > 0) SelectEntry(publicFolders[0]);
        }
        else if (selectedFolder is { } publicSelection) ShowFolder(publicSelection);
        RefreshTagChoices();
        if (HasOrganizerSelection) RefreshOrganizerGallery();
        details.Clear();
        DetailsButton.IsEnabled = false;
        Status.Text = "Protected folders locked.";
        foreach (Window window in OwnedWindows.Cast<Window>().ToArray())
            if (window.Title == "MickCasa scan details") window.Close();
        RefreshProtectionControls();
    }

    private void ClearFolderSelection()
    {
        using var trace = CodeTrace.Enter();
        changingFolders = true;
        try
        {
            if (selectedFolder is { } previous) previous.IsSelected = false;
            selectedFolder = null;
            RootPath.Text = "";
            FolderTitle.Text = "Photo library";
            FolderTitle.ToolTip = null;
            tileIndexes.Clear();
            galleryGroups.Clear();
            rows.Clear();
            UpdateCount();
            RefreshProtectionControls();
        }
        finally { changingFolders = false; }
    }

    private bool AskForPassword(FolderProtection current)
    {
        using var trace = CodeTrace.Enter();
        string? password = PromptPassword(create: false);
        if (password is null) return false;
        if (current.Matches(password)) return true;
        MessageBox.Show(this, "The password is incorrect.", "Protected folders", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private string? PromptPassword(bool create)
    {
        using var trace = CodeTrace.Enter();
        var dialog = new ProtectionPasswordWindow(create) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.Password : null;
    }

    internal void OpenPhotoFolder(Photo photo)
    {
        using var trace = CodeTrace.Enter();
        if (closing || (!protectedUnlocked && IsProtected(photo.Folder))) return;
        try
        {
            if (!Directory.Exists(photo.Folder))
                throw new DirectoryNotFoundException("The photo's folder is unavailable.");
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            start.ArgumentList.Add(photo.Folder);
            Process.Start(start)?.Dispose();
        }
        catch (Exception error) when (error is IOException or Win32Exception or UnauthorizedAccessException)
        {
            trace?.Fail(error);
            Report("Could not open the photo's folder", error);
        }
    }
}
