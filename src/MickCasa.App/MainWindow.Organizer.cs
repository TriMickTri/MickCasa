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
    private bool editingTags;

    private bool HasOrganizerSelection => AlbumList.SelectedItem is Album || TagList.SelectedItem is string ||
        LibraryList.SelectedItem is LibraryView;

    private async void CreateAlbum(object sender, RoutedEventArgs e)
    {
        if (PromptOrganizer("New album", "Album name", "") is { } name)
            await SaveAlbum(name, null);
    }

    private async void SelectAlbum(object sender, SelectionChangedEventArgs e)
    {
        if (changingFolders || closing || AlbumList.SelectedItem is not Album album) return;

        SelectOrganizerGroup(AlbumList);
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
        SelectOrganizerGroup(TagList);
        RefreshOrganizerGallery();
    }

    private void SelectOrganizerGroup(ListBox activeList)
    {
        changingFolders = true;
        if (activeList != AlbumList) AlbumList.SelectedItem = null;
        if (activeList != TagList) TagList.SelectedItem = null;
        if (activeList != LibraryList) LibraryList.SelectedItem = null;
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
         TagList.SelectedItem is string tag && tagIndex.TryGetValue(tag, out var paths) && paths.Contains(photo.Path) ||
         LibraryList.SelectedItem is LibraryView library && MatchesLibrary(photo, library)) &&
        (protectedUnlocked || !IsProtected(photo.Folder));

    private void RefreshOrganizerGallery()
    {
        IEnumerable<Photo> items;
        if (AlbumList.SelectedItem is Album album)
        {
            FolderTitle.Text = album.Name;
            items = FindOrganizerItems(albumPaths);
        }
        else if (TagList.SelectedItem is string tag && tagIndex.TryGetValue(tag, out var taggedPaths))
        {
            FolderTitle.Text = tag;
            items = FindOrganizerItems(taggedPaths);
        }
        else if (LibraryList.SelectedItem is LibraryView library)
        {
            FolderTitle.Text = library.Label;
            items = library.Filter == LibraryFilter.Favorites ? FindOrganizerItems(favorites)
                : folderEntries.Values.SelectMany(entries => entries.Values).Where(CanView)
                    .SelectMany(folder => folder.Photos.Values).Where(photo => MatchesLibrary(photo, library));
        }
        else return;
        FolderTitle.ToolTip = null;
        RootPath.Text = "";
        RefreshProtectionControls();
        tileIndexes.Clear();
        galleryGroups.Clear();
        rows.Clear();
        foreach (Photo item in items.OrderBy(photo => photo.Path, PathComparer))
            if (!tileIndexes.ContainsKey(item.Path)) SetTile(item);
        UpdateCount();
    }

    private IEnumerable<Photo> FindOrganizerItems(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            if (FindMediaFolder(path) is { } folder) yield return folder.Photos[path];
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
            ViewerAlbums.Text = metadata.Albums.Count == 0 ? "None" : string.Join(", ", metadata.Albums);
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
        if (editingTags || closing || !protectedUnlocked && IsProtected(photo.Folder)) return;
        SetTagEditing(true);
        try
        {
            var existing = await Task.Run(() => catalog.ReadTags(photo.Path));
            if (closing || !protectedUnlocked && IsProtected(photo.Folder)) return;
            var dialog = new EditTagsWindow(photo.Name, existing, TagList.Items.OfType<string>().ToArray()) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var tags = dialog.Tags;
            await Task.Run(() => catalog.SaveTags(photo.Path, tags));
            await ApplySavedTags(photo, tags);
        }
        catch (SqliteException error) { Report("Could not update tags", error); }
        finally { SetTagEditing(false); }
    }

    private void StartViewerTag(object sender, RoutedEventArgs e)
    {
        ShowAddViewerTag.Visibility = Visibility.Collapsed;
        ViewerTagEditor.Visibility = Visibility.Visible;
        ViewerTagInput.Focus();
    }

    private void ResetViewerTagEditor()
    {
        ViewerTagInput.Clear();
        ViewerTagEditor.Visibility = Visibility.Collapsed;
        ShowAddViewerTag.Visibility = Visibility.Visible;
    }

    private void OnViewerTagInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        AddViewerTag(sender, e);
    }

    private async void AddViewerTag(object sender, RoutedEventArgs e)
    {
        if (ViewerTagInput.Text.Trim() is { Length: > 0 } tag && await ChangeViewerTag(tag, present: true))
            ViewerTagInput.Clear();
    }

    private async void RemoveViewerTag(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: string tag }) await ChangeViewerTag(tag, present: false);
    }

    private async Task<bool> ChangeViewerTag(string tag, bool present)
    {
        if (editingTags || closing || viewerIndex < 0 || viewerIndex >= viewerPhotos.Length) return false;
        var photo = viewerPhotos[viewerIndex];
        if (!protectedUnlocked && IsProtected(photo.Folder)) return false;
        SetTagEditing(true);
        try
        {
            var tags = await Task.Run(() =>
            {
                catalog.SetTag(photo.Path, tag, present);
                return catalog.ReadTags(photo.Path);
            });
            await ApplySavedTags(photo, tags);
            return IsViewerItem(photo.Path);
        }
        catch (SqliteException error)
        {
            Report("Could not update tags", error);
            return false;
        }
        finally { SetTagEditing(false); }
    }

    private void SetTagEditing(bool active)
    {
        editingTags = active;
        ShowAddViewerTag.IsEnabled = !active;
        SaveViewerTag.IsEnabled = !active;
        ViewerTags.IsEnabled = !active;
    }

    private async Task ApplySavedTags(Photo photo, IReadOnlyList<string> tags)
    {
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
            Background = (Brush)FindResource("Panel"), Foreground = (Brush)FindResource("Ink"),
            FontFamily = FontFamily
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
