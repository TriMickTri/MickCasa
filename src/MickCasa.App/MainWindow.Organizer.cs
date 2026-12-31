using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using MickCasa.Catalog;

namespace MickCasa.App;

public partial class MainWindow
{
    private readonly ObservableCollection<Album> albums = [];
    private HashSet<string> albumPaths = new(PathComparer);
    private Dictionary<string, HashSet<string>> tagIndex = new(PathComparer);
    private int viewerOrganizerRequest;

    private bool HasOrganizerSelection => AlbumList.SelectedItem is Album || TagList.SelectedItem is string;

    private async void CreateAlbum(object sender, RoutedEventArgs e)
    {
        if (PromptOrganizer("New album", "Album name", "") is { } name)
            await SaveAlbum(name, null);
    }

    private async void SelectAlbum(object sender, SelectionChangedEventArgs e)
    {
        if (closing || AlbumList.SelectedItem is not Album album) return;

        SelectOrganizerGroup(TagList);
        albumPaths = new HashSet<string>(PathComparer);
        RefreshOrganizerGallery();
        try
        {
            var paths = await Task.Run(() => catalog.ReadAlbumPaths(album.Id));
            if (closing || !Equals(AlbumList.SelectedItem, album)) return;
            albumPaths.UnionWith(paths);
            RefreshOrganizerGallery();
        }
        catch (SqliteException error) { Report("Could not open the album", error); }
    }

    private void SelectTag(object sender, SelectionChangedEventArgs e)
    {
        if (changingFolders || closing || TagList.SelectedItem is not string) return;
        SelectOrganizerGroup(AlbumList);
        RefreshOrganizerGallery();
    }

    private void SelectOrganizerGroup(ListBox otherList)
    {
        changingFolders = true;
        otherList.SelectedItem = null;
        if (selectedFolder is { } previous) previous.IsSelected = false;
        selectedFolder = null;
        changingFolders = false;
    }

    private FolderEntry? FindMediaFolder(string path)
    {
        if (Path.GetDirectoryName(path) is not { } folder) return null;
        foreach (var entries in folderEntries.Values)
            if (entries.TryGetValue(folder, out var entry) && CanView(entry) && entry.Photos.ContainsKey(path))
                return entry;
        return null;
    }

    private bool IsInOrganizerGallery(Photo photo) =>
        (AlbumList.SelectedItem is Album && albumPaths.Contains(photo.Path) ||
         TagList.SelectedItem is string tag && tagIndex.TryGetValue(tag, out var paths) && paths.Contains(photo.Path)) &&
        (protectedUnlocked || !IsProtected(photo.Folder));

    private void RefreshOrganizerGallery()
    {
        IEnumerable<string> paths;
        if (AlbumList.SelectedItem is Album album)
        {
            FolderTitle.Text = album.Name;
            paths = albumPaths;
        }
        else if (TagList.SelectedItem is string tag && tagIndex.TryGetValue(tag, out var taggedPaths))
        {
            FolderTitle.Text = tag;
            paths = taggedPaths;
        }
        else return;
        FolderTitle.ToolTip = null;
        RootPath.Text = "";
        RefreshProtectionControls();
        tileIndexes.Clear();
        galleryGroups.Clear();
        rows.Clear();
        foreach (string path in paths.OrderBy(path => path, PathComparer))
            if (FindMediaFolder(path) is { } folder) SetTile(folder.Photos[path]);
        UpdateCount();
    }

    private void RefreshTagChoices()
    {
        string? previous = TagList.SelectedItem as string;
        var available = tagIndex.Where(pair => pair.Value.Any(path => FindMediaFolder(path) is not null))
            .Select(pair => pair.Key).OrderBy(tag => tag, PathComparer).ToArray();
        if (TagList.ItemsSource is IEnumerable<string> current && current.SequenceEqual(available)) return;

        changingFolders = true;
        TagList.ItemsSource = available;
        TagList.SelectedItem = available.FirstOrDefault(tag => PathComparer.Equals(tag, previous));
        changingFolders = false;
        if (previous is not null && TagList.SelectedItem is null)
        {
            if (publicFolders.FirstOrDefault() is { } folder) SelectEntry(folder);
            else ClearFolderSelection();
        }
    }

    private async Task RefreshViewerOrganizer(string path)
    {
        int request = ++viewerOrganizerRequest;
        try
        {
            var metadata = await Task.Run(() => (Albums: catalog.ReadAlbumNames(path), Tags: catalog.ReadTags(path)));
            if (request != viewerOrganizerRequest || !IsViewerItem(path)) return;
            ViewerAlbums.Text = $"Albums: {(metadata.Albums.Count == 0 ? "None" : string.Join(", ", metadata.Albums))}";
            ViewerTags.ItemsSource = metadata.Tags;
            ViewerNoTags.Visibility = metadata.Tags.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (SqliteException error)
        {
            if (request == viewerOrganizerRequest && IsViewerItem(path))
                Report("Could not read albums and tags", error);
        }
    }

    private bool IsViewerItem(string path) => !closing && Viewer.Visibility == Visibility.Visible &&
        viewerIndex >= 0 && viewerIndex < viewerPhotos.Length && PathComparer.Equals(viewerPhotos[viewerIndex].Path, path);

    private void AddViewerItemToAlbum(object sender, RoutedEventArgs e)
    {
        if (viewerIndex >= 0 && viewerIndex < viewerPhotos.Length) AddToAlbum(viewerPhotos[viewerIndex]);
    }

    private void EditViewerItemTags(object sender, RoutedEventArgs e)
    {
        if (viewerIndex >= 0 && viewerIndex < viewerPhotos.Length) EditTags(viewerPhotos[viewerIndex]);
    }

    private void BrowseViewerTag(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Content: string tag }) return;
        string? available = TagList.Items.OfType<string>().FirstOrDefault(value => PathComparer.Equals(value, tag));
        if (available is null) return;
        ClosePhoto(sender, e);
        TagList.SelectedItem = available;
    }

    internal async void AddToAlbum(Photo photo)
    {
        if (closing || !protectedUnlocked && IsProtected(photo.Folder)) return;
        var names = albums.Select(album => album.Name).ToArray();
        if (PromptOrganizer("Add to album", "Choose an album or enter a new name.", "", names) is { } name)
            await SaveAlbum(name, photo);
    }

    private async Task SaveAlbum(string name, Photo? photo)
    {
        try
        {
            var album = await Task.Run(() => catalog.SaveAlbum(name, photo?.Path));
            if (closing) return;
            if (!albums.Contains(album))
            {
                int index = 0;
                while (index < albums.Count && PathComparer.Compare(albums[index].Name, album.Name) < 0) index++;
                albums.Insert(index, album);
            }
            if (photo is null) AlbumList.SelectedItem = album;
            else
            {
                if (Equals(AlbumList.SelectedItem, album) && albumPaths.Add(photo.Path) && IsInOrganizerGallery(photo))
                {
                    SetTile(photo);
                    UpdateCount();
                }
                Status.Text = $"Added to {album.Name}.";
                if (IsViewerItem(photo.Path)) await RefreshViewerOrganizer(photo.Path);
            }
        }
        catch (SqliteException error) { Report("Could not save the album", error); }
    }

    internal async void EditTags(Photo photo)
    {
        if (closing || !protectedUnlocked && IsProtected(photo.Folder)) return;
        try
        {
            var existing = await Task.Run(() => catalog.ReadTags(photo.Path));
            if (closing || !protectedUnlocked && IsProtected(photo.Folder)) return;
            var dialog = new EditTagsWindow(photo.Name, existing, TagList.Items.OfType<string>().ToArray()) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var tags = dialog.Tags;
            await Task.Run(() => catalog.SaveTags(photo.Path, tags));
            if (closing) return;
            foreach (var paths in tagIndex.Values) paths.Remove(photo.Path);
            foreach (string tag in tags)
            {
                if (!tagIndex.TryGetValue(tag, out var paths))
                    tagIndex.Add(tag, paths = new HashSet<string>(PathComparer));
                paths.Add(photo.Path);
            }
            RefreshTagChoices();
            if (TagList.SelectedItem is string) RefreshOrganizerGallery();
            Status.Text = "Tags saved.";
            if (IsViewerItem(photo.Path)) await RefreshViewerOrganizer(photo.Path);
        }
        catch (SqliteException error) { Report("Could not update tags", error); }
    }

    private string? PromptOrganizer(string title, string label, string initial, string[]? choices = null)
    {
        var text = new TextBox { Text = initial };
        var combo = new ComboBox { IsEditable = true, ItemsSource = choices, SelectedIndex = choices is { Length: > 0 } ? 0 : -1 };
        FrameworkElement input = choices is null ? text : combo;
        System.Windows.Automation.AutomationProperties.SetName(input, title);
        input.Margin = new Thickness(0, 8, 0, 14);
        var dialog = new Window
        {
            Owner = this, Title = title, Width = 430, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("Panel"), Foreground = (Brush)FindResource("Ink")
        };
        var saveButton = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(saveButton);
        buttons.Children.Add(cancel);
        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(input);
        content.Children.Add(buttons);
        dialog.Content = content;
        string? result = null;
        saveButton.Click += (_, _) =>
        {
            string value = (choices is null ? text.Text : combo.Text).Trim();
            if (value.Length == 0) { input.Focus(); return; }
            result = value;
            dialog.DialogResult = true;
        };
        dialog.Loaded += (_, _) => { input.Focus(); text.SelectAll(); };
        return dialog.ShowDialog() == true ? result : null;
    }
}
