using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.VisualBasic.FileIO;
using MickCasa.Catalog;
using MickCasa.Indexing;

namespace MickCasa.App;

internal enum PhotoAction { Move, Copy, Send, Delete }

public partial class MainWindow : Window
{
    private sealed class FolderEntry(string root, string path, FolderEntry? parent) : INotifyPropertyChanged
    {
        private bool isExpanded;
        private bool isSelected;
        public string Root { get; } = root;
        public string Path { get; } = path;
        public string Label { get; } = FolderName(path);
        public FolderEntry? Parent { get; } = parent;
        public ObservableCollection<FolderEntry> Children { get; } = [];
        public Dictionary<string, Photo> Photos { get; } = new(PathComparer);
        public bool IsInFolderTree { get; set; }

        public bool IsExpanded
        {
            get
            {
                using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_IsExpanded");
                try
                {
                    return isExpanded;
                }
                catch (Exception traceError)
                {
                    trace?.Fail(traceError);
                    throw;
                }
            }
            set
            {
                using var trace = global::MickCasa.Catalog.CodeTrace.Enter("set_IsExpanded");
                try
                {
                    Set(ref isExpanded, value, nameof(IsExpanded));
                }
                catch (Exception traceError)
                {
                    trace?.Fail(traceError);
                    throw;
                }
            }
        }

        public bool IsSelected
        {
            get
            {
                using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_IsSelected");
                try
                {
                    return isSelected;
                }
                catch (Exception traceError)
                {
                    trace?.Fail(traceError);
                    throw;
                }
            }
            set
            {
                using var trace = global::MickCasa.Catalog.CodeTrace.Enter("set_IsSelected");
                try
                {
                    Set(ref isSelected, value, nameof(IsSelected));
                }
                catch (Exception traceError)
                {
                    trace?.Fail(traceError);
                    throw;
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set(ref bool field, bool value, string property)
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Set");
            try
            {
                if (field == value) return;
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    private readonly ObservableCollection<FolderEntry> folders = [];
    private sealed class GalleryRow(string? heading, ObservableCollection<Photo?>? tiles)
    {
        public string? Heading { get; } = heading;
        public ObservableCollection<Photo?>? Tiles { get; } = tiles;
    }
    private sealed class GalleryGroup(GalleryRow heading)
    {
        public GalleryRow Heading { get; } = heading;
        public GalleryRow LastRow { get; set; } = heading;
        public int ItemCount { get; set; }
    }

    private readonly ObservableCollection<GalleryRow> rows = [];
    private readonly SortedList<string, GalleryGroup> galleryGroups = new(PathComparer);
    private readonly Dictionary<string, Dictionary<string, FolderEntry>> folderEntries = new(PathComparer);
    private readonly Dictionary<string, (ObservableCollection<Photo?> Tiles, int Column)> tileIndexes = new(PathComparer);
    private readonly Queue<string> details = new();
    private readonly SemaphoreSlim previewSlot = new(1);
    private readonly Stopwatch firstTile = new();
    private readonly DispatcherTimer inputProbe = new(DispatcherPriority.Input);
    private readonly Stopwatch probeClock = new();
    private double maxProbeDelay;
    private bool firstTileQueued;
    private PhotoCatalog catalog = null!;
    private FolderEntry? selectedFolder;
    private Task scan = Task.CompletedTask;
    private Task addFolders = Task.CompletedTask;
    private Task photoAction = Task.CompletedTask;
    private bool changingPhoto;
    private Task save = Task.CompletedTask;
    private CancellationTokenSource? scanning;
    private CancellationTokenSource? preview;
    private bool changingFolders, closing, closeReady;
    private Button? opener;
    private Photo[] viewerPhotos = [];
    private int viewerIndex;
    private int columns;
    private string thumbnailSize = "Medium";
    private static string ThumbnailSizePath
    {
        get
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_ThumbnailSizePath");
            try
            {
                return Path.Combine(CatalogDirectory, "thumbnail-size.txt");
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }

    internal bool CanChangePhotos
    {
        get
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_CanChangePhotos");
            try
            {
                return !closing && !changingPhoto && scanning is null && ChooseButton.IsEnabled;
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }

    private PhotoImaging Imaging { get; }
    private static string? PortableDirectory =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "mickcasa-portable"))
            ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))
            : null;

    internal static string CatalogDirectory
    {
        get
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_CatalogDirectory");
            try
            {
                if (PortableDirectory is not null) return Path.Combine(AppContext.BaseDirectory, "Data");
                return Path.GetFullPath(
                        Environment.GetEnvironmentVariable("MICKCASA_DATA_DIR") ??
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MickCasa"));
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }

    public MainWindow()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("MainWindow");
        try
        {
            Imaging = new PhotoImaging(Path.Combine(CatalogDirectory, "thumbnails"));
            InitializeComponent();
            var release = App.ReleaseIdentifier.Split('+', 2);
            Title = release.Length == 2
                ? $"MickCasa {release[0]} · Build {release[1].Split('.', 2)[0]}"
                : $"MickCasa {release[0]}";
            InitializeGallery();
            FolderList.ItemsSource = publicFolders;
            PhotoRows.ItemsSource = rows;
            AlbumList.ItemsSource = albums;
            LibraryList.ItemsSource = libraryViews;
            inputProbe.Interval = TimeSpan.FromMilliseconds(50);
            inputProbe.Tick += (_, _) =>
            {
                maxProbeDelay = Math.Max(maxProbeDelay, probeClock.Elapsed.TotalMilliseconds - inputProbe.Interval.TotalMilliseconds);
                probeClock.Restart();
            };
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    internal ImageSource LoadThumbnail(string key)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("LoadThumbnail");
        try
        {
            if (catalog.ReadThumbnail(key) is { } bytes) return PhotoImaging.DecodeThumbnail(bytes);
            try { return Imaging.LoadLegacyThumbnail(key); }
            catch (IOException)
            {
                // A scan may have imported the file after the initial database lookup.
                if (catalog.ReadThumbnail(key) is { } migrated) return PhotoImaging.DecodeThumbnail(migrated);
                throw;
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private static string ReadThumbnailSize()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ReadThumbnailSize");
        try
        {
            try { return File.ReadAllText(ThumbnailSizePath).Trim(); }
            catch (IOException) { return "Medium"; }
            catch (UnauthorizedAccessException) { return "Medium"; }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("OpenSettings");
        try
        {
            bool tracing = CodeTrace.ReadSetting(CatalogDirectory);
            var dialog = new SettingsWindow(folders.Select(folder => folder.Path), thumbnailSize, tracing) { Owner = this };
            if (dialog.ShowDialog() != true) return;

            if (dialog.CodeTraceEnabled != tracing)
            {
                try { CodeTrace.SaveSetting(CatalogDirectory, dialog.CodeTraceEnabled); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Report("Could not save the Code trace setting", error);
                }
            }
            if (dialog.SelectedThumbnailSize != thumbnailSize) ChangeThumbnailSize(dialog.SelectedThumbnailSize);
            var requested = dialog.Roots.ToHashSet(PathComparer);
            var added = dialog.Roots.Where(path => !folderEntries.ContainsKey(path)).ToArray();
            var removed = folders.Select(folder => folder.Path).Where(path => !requested.Contains(path)).ToArray();
            if (added.Length == 0 && removed.Length == 0) return;
            if (Viewer.Visibility == Visibility.Visible) ClosePhoto(sender, e);
            addFolders = UpdateTrackedFolders(added, removed);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ChangeThumbnailSize(string size)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ChangeThumbnailSize");
        try
        {
            ApplyThumbnailSize(size);
            try
            {
                Directory.CreateDirectory(CatalogDirectory);
                string path = ThumbnailSizePath;
                string temporaryPath = path + ".tmp";
                File.WriteAllText(temporaryPath, size);
                File.Move(temporaryPath, path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Report("Could not save thumbnail size", error);
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async void Initialize(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Initialize");
        try
        {
            Loaded -= Initialize;
            try
            {
                firstTile.Restart();
                string? portableDirectory = PortableDirectory;
                string? portablePhotos = portableDirectory is null ? null : Path.Combine(portableDirectory, "Family Photos");
                var loaded = await Task.Run(() =>
                {
                    var database = new PhotoCatalog(CatalogDirectory);
                    bool firstPortableScan = portablePhotos is not null &&
                        database.PreparePortable(portableDirectory!, portablePhotos);
                    return (Catalog: database, Protection: FolderProtection.Load(CatalogDirectory, portableDirectory),
                        FirstPortableScan: firstPortableScan, Selection: database.ReadSelection(), Albums: database.ReadAlbums(),
                        Rotations: database.ReadRotations(), Tags: database.ReadTagIndex(), Favorites: database.ReadFavorites(),
                        Roots: database.ReadRoots().Select(path => (Path: path, Snapshot: database.Read(path))).ToArray());
                });
                if (closing) return;
                catalog = loaded.Catalog;
                rotations = loaded.Rotations;
                tagIndex = loaded.Tags;
                favorites.UnionWith(loaded.Favorites);
                foreach (var album in loaded.Albums) albums.Add(album);
                NewAlbumButton.IsEnabled = true;
                protection = loaded.Protection;
                foreach (var (path, snapshot) in loaded.Roots) LoadRoot(path, snapshot);
                RefreshTagChoices();
                if (folders.Count > 0)
                {
                    var (root, folder) = loaded.Selection;
                    var preferred = publicFolders.FirstOrDefault();
                    if (root is not null && folderEntries.TryGetValue(root, out var entries))
                    {
                        var saved = entries.GetValueOrDefault(folder ?? root, entries[root]);
                        if (saved.IsInFolderTree && CanView(saved)) preferred = saved;
                    }
                    if (preferred is not null) SelectEntry(preferred);
                    else UpdateCount();
                    Status.Text = "Cached catalog loaded. Rescan to check for changes.";
                }
                else Status.Text = "Ready";
                if (loaded.FirstPortableScan && portablePhotos is not null && Directory.Exists(portablePhotos))
                    StartScan([portablePhotos]);
            }
            catch (Exception error) { Report("Could not load the catalog", error); }
            finally { UpdateScanControls(); RefreshProtectionControls(); }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void LoadRoot(string path, CatalogSnapshot snapshot)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("LoadRoot");
        try
        {
            folderEntries.Add(path, new Dictionary<string, FolderEntry>(PathComparer));
            AddFolder(path, path).IsExpanded = true;
            foreach (string folder in snapshot.Folders) AddFolder(path, folder);
            foreach (Photo photo in snapshot.Photos)
            {
                var entry = AddFolder(path, photo.Folder);
                entry.Photos[photo.Path] = photo;
                RevealMediaFolder(entry);
                if (photo.Error is not null && !IsProtected(photo.Folder)) AddDetail($"{photo.Path}: {photo.Error}");
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ChooseFolder");
        try
        {
            var picker = new OpenFolderDialog { Title = "Add folders to scan", Multiselect = true };
            if (selectedFolder is { } current) picker.InitialDirectory = current.Root;
            if (picker.ShowDialog(this) != true) return;

            if (Viewer.Visibility == Visibility.Visible) ClosePhoto(sender, e);
            var added = picker.FolderNames.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
                .Distinct(PathComparer).Where(path => !folderEntries.ContainsKey(path)).ToArray();
            if (added.Length == 0)
            {
                Status.Text = "Those folders are already tracked.";
                return;
            }
            addFolders = UpdateTrackedFolders(added, [], selectNewFolder: true);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async Task UpdateTrackedFolders(string[] added, string[] removed, bool selectNewFolder = false)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("UpdateTrackedFolders");
        try
        {
            ScanButton.IsEnabled = SettingsButton.IsEnabled = ChooseButton.IsEnabled = false;
            try
            {
                if (PortableDirectory is { } portable && added.Any(path =>
                    PathComparer.Equals(portable, path) || !ContainsPath(portable, path)))
                {
                    Status.Text = "Choose folders inside the portable MickCasa drive.";
                    return;
                }
                var snapshots = await Task.Run(() =>
                {
                    var cached = added.Select(path => (Path: path, Snapshot: catalog.Read(path))).ToArray();
                    catalog.UpdateRoots(added, removed);
                    return cached;
                });
                if (closing) return;
                changingFolders = true;
                foreach (string path in removed)
                {
                    foreach (var entry in folderEntries[path].Values)
                        HideFolder(entry);
                    folders.Remove(folderEntries[path][path]);
                    folderEntries.Remove(path);
                }
                foreach (var (path, snapshot) in snapshots) LoadRoot(path, snapshot);
                changingFolders = false;

                RefreshTagChoices();
                if (!selectNewFolder && HasOrganizerSelection)
                {
                    RefreshOrganizerGallery();
                }
                else if (folders.Count == 0)
                {
                    ClearFolderSelection();
                }
                else if (selectNewFolder || selectedFolder is null || !folderEntries.ContainsKey(selectedFolder.Root))
                {
                    var preferred = added.Select(path => folderEntries[path][path]).FirstOrDefault(entry => entry.IsInFolderTree && CanView(entry))
                        ?? publicFolders.FirstOrDefault();
                    if (preferred is null) ClearFolderSelection();
                    else { SelectEntry(preferred); SaveSelection(); }
                }

                Status.Text = "Tracked folders updated.";
                if (added.Length > 0)
                {
                    firstTile.Restart();
                    StartScan(added);
                }
            }
            catch (Exception error) { Report("Could not update tracked folders", error); }
            finally
            {
                changingFolders = false;
                if (scanning is null) UpdateScanControls();
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void SelectFolder(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SelectFolder");
        try
        {
            if (changingFolders || closing || e.NewValue is not FolderEntry selected || !CanView(selected) ||
                ReferenceEquals(selectedFolder, selected)) return;
            if (selectedFolder is { } previous) previous.IsSelected = false;
            ShowFolder(selected);
            SaveSelection();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void AttachFolderMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem { ContextMenu: null } row) return;

        var open = new MenuItem { Header = "Open in File Explorer" };
        open.Click += OpenFolderInExplorer;
        row.ContextMenu = new ContextMenu { Items = { open } };
    }

    private void OpenFolderInExplorer(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item ||
            ItemsControl.ItemsControlFromItemContainer(item) is not ContextMenu
            {
                PlacementTarget: TreeViewItem { DataContext: FolderEntry folder }
            } || !CanView(folder))
            return;

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = folder.Path,
                Verb = "open",
                UseShellExecute = true
            });
        }
        catch (Win32Exception error)
        {
            Report("Could not open the folder in File Explorer", error);
        }
    }

    private void SelectEntry(FolderEntry selected)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SelectEntry");
        try
        {
            if (!selected.IsInFolderTree || !CanView(selected)) return;
            changingFolders = true;
            ExpandFolderAncestors(selected);
            if (selectedFolder is { } previous && !ReferenceEquals(previous, selected)) previous.IsSelected = false;
            selected.IsSelected = true;
            changingFolders = false;
            ShowFolder(selected);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void SaveSelection()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SaveSelection");
        try
        {
            if (selectedFolder is not { } folder) return;
            save = PersistSelection(save, folder.Root, folder.Path);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async Task PersistSelection(Task prior, string path, string folder)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("PersistSelection");
        try
        {
            try
            {
                await prior;
                await Task.Run(() => catalog.SaveSelection(path, folder));
            }
            catch (Exception error) { Report("Could not save the selected folder", error); }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private FolderEntry AddFolder(string root, string path)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("AddFolder");
        try
        {
            var entries = folderEntries[root];
            if (entries.TryGetValue(path, out var existing)) return existing;
            var parent = PathComparer.Equals(path, root) ? null : AddFolder(root, Path.GetDirectoryName(path)!);
            var entry = new FolderEntry(root, path, parent);
            entries.Add(path, entry);
            if (parent is null) InsertFolder(folders, entry);
            return entry;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void RevealMediaFolder(FolderEntry folder)
    {
        if (folder.IsInFolderTree) return;
        if (folder.Parent is { } parent && IsProtected(parent.Path) == IsProtected(folder.Path))
            RevealMediaFolder(parent);
        InsertFolder(DisplaySiblings(folder), folder);
        folder.IsInFolderTree = true;
    }

    private void HideFolder(FolderEntry folder)
    {
        if (!folder.IsInFolderTree) return;
        DisplaySiblings(folder).Remove(folder);
        folder.IsInFolderTree = false;
    }

    private void PruneEmptyBranch(FolderEntry folder)
    {
        for (FolderEntry? entry = folder; entry is { IsInFolderTree: true, Photos.Count: 0, Children.Count: 0 };)
        {
            HideFolder(entry);
            if (entry.Parent is not { } parent || IsProtected(parent.Path) != IsProtected(entry.Path)) break;
            entry = parent;
        }
    }

    private static void InsertFolder(ObservableCollection<FolderEntry> siblings, FolderEntry entry)
    {
        using var trace = CodeTrace.Enter();
        int low = 0, high = siblings.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            int comparison = PathComparer.Compare(siblings[middle].Label, entry.Label);
            if (comparison == 0) comparison = PathComparer.Compare(siblings[middle].Path, entry.Path);
            if (comparison < 0) low = middle + 1;
            else high = middle;
        }
        siblings.Insert(low, entry);
    }

    private static string FolderName(string path)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("FolderName");
        try
        {
            string name = Path.GetFileName(path);
            return name.Length == 0 ? path : name;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ShowFolder(FolderEntry folder)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ShowFolder");
        try
        {
            selectedFolder = folder;
            AlbumList.SelectedItem = null;
            TagList.SelectedItem = null;
            LibraryList.SelectedItem = null;
            RefreshProtectionControls();
            RootPath.Text = folder.Path;
            FolderTitle.Text = folder.Label;
            FolderTitle.ToolTip = folder.Path;
            tileIndexes.Clear();
            galleryGroups.Clear();
            rows.Clear();
            foreach (var descendant in folderEntries[folder.Root].Values
                         .Where(IsInGallery).OrderBy(entry => entry.Path, PathComparer))
                foreach (Photo photo in descendant.Photos.Values.OrderBy(photo => photo.Name, PathComparer))
                    SetTile(photo);
            if (VisualTreeHelper.GetChildrenCount(PhotoRows) > 0 &&
                VisualTreeHelper.GetChild(PhotoRows, 0) is Decorator { Child: ScrollViewer viewer })
                viewer.ScrollToTop();
            UpdateCount();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private bool IsInGallery(FolderEntry folder) =>
        selectedFolder is { } selected && PathComparer.Equals(selected.Root, folder.Root) &&
        ContainsPath(selected.Path, folder.Path) && CanView(folder);

    private void ExpandFolderAncestors(FolderEntry folder)
    {
        var ancestors = new Stack<FolderEntry>();
        bool isProtected = IsProtected(folder.Path);
        if (isProtected) ProtectedSection.IsExpanded = true;
        else FoldersSection.IsExpanded = true;
        for (var parent = folder.Parent; parent is not null && IsProtected(parent.Path) == isProtected; parent = parent.Parent)
            ancestors.Push(parent);
        while (ancestors.TryPop(out var parent)) parent.IsExpanded = true;
    }

    private void SetTile(Photo photo)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SetTile");
        try
        {
            if (!tileIndexes.TryGetValue(photo.Path, out var slot))
            {
                if (!galleryGroups.TryGetValue(photo.Folder, out var group))
                {
                    string? heading = selectedFolder is not { } selected ? photo.Folder
                        : PathComparer.Equals(photo.Folder, selected.Path)
                            ? null : Path.GetRelativePath(selected.Path, photo.Folder);
                    group = new GalleryGroup(new GalleryRow(heading, null));
                    galleryGroups.Add(photo.Folder, group);
                    int next = galleryGroups.IndexOfKey(photo.Folder) + 1;
                    if (next == galleryGroups.Count) rows.Add(group.Heading);
                    else rows.Insert(rows.IndexOf(galleryGroups.Values[next].Heading), group.Heading);
                }
                int column = group.ItemCount % columns;
                if (column == 0)
                {
                    var row = new GalleryRow(null, new ObservableCollection<Photo?>(new Photo?[columns]));
                    if (ReferenceEquals(group.LastRow, rows[^1])) rows.Add(row);
                    else rows.Insert(rows.IndexOf(group.LastRow) + 1, row);
                    group.LastRow = row;
                }
                group.ItemCount++;
                slot = (group.LastRow.Tiles!, column);
                tileIndexes.Add(photo.Path, slot);
            }
            slot.Tiles[slot.Column] = photo;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void UpdateCount()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("UpdateCount");
        try
        {
            int count = tileIndexes.Count;
            PhotoCount.Text = selectedFolder is null && !HasOrganizerSelection ? "" : count == 1 ? "1 item" : $"{count:N0} items";
            EmptyMessage.Text = AlbumList.SelectedItem is Album ? "No available items in this album."
                : TagList.SelectedItem is string ? "No available items with this tag."
                : LibraryList.SelectedItem is LibraryView ? "No items in this view."
                : selectedFolder is null ? (protectedFolders.Count > 0 && !protectedUnlocked ? "Unlock protected folders to view their contents."
                    : folders.Count == 0 ? "Add folders to begin." : scanning is null ? "No indexed photos or videos in tracked folders." : "Looking for photos and videos…")
                : scanning is null ? "No indexed photos or videos in this folder." : "Looking for photos and videos…";
            EmptyMessage.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ScanOrCancel(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ScanOrCancel");
        try
        {
            if (scanning is not null)
            {
                scanning.Cancel();
                ScanButton.IsEnabled = false;
                Status.Text = "Stopping scan…";
            }
            else if (folders.Count > 0)
            {
                if (tileIndexes.Count == 0) firstTile.Restart();
                StartScan(folders.Select(folder => folder.Path).ToArray());
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void UpdateScanControls()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("UpdateScanControls");
        try
        {
            ChooseButton.IsEnabled = SettingsButton.IsEnabled =
                !closing && !changingPhoto && catalog is not null && scanning is null;
            ScanButton.IsEnabled = !closing && !changingPhoto && folders.Count > 0;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    internal void RunPhotoAction(Photo photo, PhotoAction action)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("RunPhotoAction");
        try
        {
            if (CanChangePhotos && (protectedUnlocked || !IsProtected(photo.Folder)))
                photoAction = ChangePhoto(photo, action);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async Task ChangePhoto(Photo photo, PhotoAction action)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ChangePhoto");
        try
        {
            changingPhoto = true;
            UpdateScanControls();
            bool changed = false;
            string? destination = null;
            try
            {
                if (!File.Exists(photo.Path))
                    throw new IOException("The original photo is unavailable. Check that its drive or folder is connected.");

                switch (action)
                {
                    case PhotoAction.Send:
                        PhotoMail.Compose(new WindowInteropHelper(this).Handle, photo.Path);
                        return;
                    case PhotoAction.Delete:
                        FileSystem.DeleteFile(photo.Path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin,
                            UICancelOption.ThrowException);
                        break;
                    case PhotoAction.Move:
                    case PhotoAction.Copy:
                        var picker = new OpenFolderDialog { Title = $"{action} photo to folder", InitialDirectory = photo.Folder };
                        if (picker.ShowDialog(this) != true) return;
                        destination = Path.Combine(picker.FolderName, photo.Name);
                        if (PathComparer.Equals(destination, photo.Path))
                            throw new IOException("Choose a destination other than the photo's current folder.");
                        await Task.Run(() =>
                        {
                            if (action == PhotoAction.Move) File.Move(photo.Path, destination, overwrite: false);
                            else File.Copy(photo.Path, destination, overwrite: false);
                        });
                        break;
                }
                changed = true;
                if (action == PhotoAction.Move && destination is not null)
                {
                    try
                    {
                        await Task.Run(() => catalog.MoveOrganizerPath(photo.Path, destination));
                        if (albumPaths.Remove(photo.Path)) albumPaths.Add(destination);
                        foreach (var taggedPaths in tagIndex.Values)
                            if (taggedPaths.Remove(photo.Path)) taggedPaths.Add(destination);
                        if (rotations.Remove(photo.Path, out int degrees)) rotations.TryAdd(destination, degrees);
                        if (favorites.Remove(photo.Path)) favorites.Add(destination);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException error)
                    {
                        Report("The file moved, but its albums and tags could not be updated", error);
                    }
                }
                if (action is PhotoAction.Move or PhotoAction.Delete)
                    ScanLog.Write(CatalogDirectory, "file-action",
                        [ScanLog.Entry(action == PhotoAction.Move ? "IMAGE_MOVED_FROM" : "IMAGE_DELETED", photo.Path)]);
                Status.Text = action switch
                {
                    PhotoAction.Move => $"Moved {photo.Name}.",
                    PhotoAction.Copy => $"Copied {photo.Name}.",
                    _ => $"Deleted {photo.Name}."
                };
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                ArgumentException or NotSupportedException or System.Security.SecurityException or EntryPointNotFoundException)
            {
                Report($"Could not {action.ToString().ToLowerInvariant()} the photo", error);
            }
            finally
            {
                changingPhoto = false;
                UpdateScanControls();
            }

            if (!changed || closing) return;
            var affected = folders.Select(folder => folder.Path).Where(root =>
                (action != PhotoAction.Copy && ContainsPath(root, photo.Path)) ||
                (destination is not null && ContainsPath(root, destination))).ToArray();
            if (affected.Length > 0) StartScan(affected);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private static bool ContainsPath(string folder, string path)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ContainsPath");
        try
        {
            string relative = Path.GetRelativePath(folder, path);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void StartScan(IReadOnlyList<string> roots)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("StartScan");
        try
        {
            var source = new CancellationTokenSource();
            scanning = source;
            UpdateScanControls();
            scan = RunScan(roots, source);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async Task RunScan(IReadOnlyList<string> roots, CancellationTokenSource source)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("RunScan");
        try
        {
            var elapsed = Stopwatch.StartNew();
            var indexer = new FolderIndexer(catalog, Imaging);
            ScanButton.Content = "Cancel scan";
            ScanActivity.Visibility = Visibility.Visible;
            Status.Text = "Scanning…";
            UpdateCount();
            maxProbeDelay = 0;
            probeClock.Restart();
            inputProbe.Start();
            try
            {
                int examined = 0, reused = 0, removed = 0, failed = 0;
                bool complete = true;
                foreach (string path in roots)
                {
                    source.Token.ThrowIfCancellationRequested();
                    var result = await Task.Run(() => indexer.ScanAsync(path, update =>
                        Dispatcher.InvokeAsync(() => ApplyUpdate(path, update), DispatcherPriority.Background).Task,
                        source.Token));
                    if (closing) return;
                    if (result.Removed > 0 || result.RemovedFolders > 0)
                    {
                        var snapshot = await Task.Run(() => catalog.Read(path));
                        if (closing) return;
                        ReconcileBrowser(path, snapshot);
                    }
                    complete &= result.Complete;
                    examined += result.Examined;
                    reused += result.Reused;
                    removed += result.Removed;
                    failed += result.Failed;
                }
                RefreshTagChoices();
                Status.Text = complete
                    ? $"Scan complete · {examined:N0} found · {reused:N0} reused · {removed:N0} removed · {failed:N0} failed"
                    : $"Scan incomplete · cached entries retained · {examined:N0} checked · {failed:N0} files failed";
                AddDetail($"Scan finished in {elapsed.Elapsed.TotalSeconds:F2} s. Longest observed dispatcher timer delay above 50 ms: {maxProbeDelay:F0} ms.");
            }
            catch (OperationCanceledException error)
            {
                trace?.Fail(error);
                Status.Text = "Scan stopped. Indexed items are available.";
            }
            catch (Exception error)
            {
                trace?.Fail(error);
                Report("Scan stopped", error);
            }
            finally
            {
                inputProbe.Stop();
                scanning = null;
                source.Dispose();
                ScanButton.Content = "Rescan";
                UpdateScanControls();
                ScanActivity.Visibility = Visibility.Collapsed;
                UpdateCount();
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ApplyUpdate(string root, ScanUpdate update)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ApplyUpdate");
        try
        {
            if (closing) return;
            foreach (string folder in update.Folders) AddFolder(root, folder);
            foreach (Photo photo in update.Photos)
            {
                var folder = AddFolder(root, photo.Folder);
                folder.Photos[photo.Path] = photo;
                RevealMediaFolder(folder);
                if (IsInGallery(folder) || IsInOrganizerGallery(photo)) SetTile(photo);
            }
            if (selectedFolder is null && !HasOrganizerSelection && publicFolders.FirstOrDefault() is { } first)
            {
                SelectEntry(first);
                SaveSelection();
            }
            foreach (string warning in update.Warnings)
                if (protection?.Paths.Any(path => warning.Contains(path, StringComparison.OrdinalIgnoreCase)) != true)
                    AddDetail(warning);
            string label = IsProtected(root) ? "protected folder" : FolderName(root);
            Status.Text = $"Scanning {label} · {update.Examined:N0} checked · {update.Reused:N0} reused · {update.Failed:N0} failed";
            UpdateCount();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ReconcileBrowser(string root, CatalogSnapshot snapshot)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ReconcileBrowser");
        try
        {
            var remainingFolders = new HashSet<string>(snapshot.Folders, PathComparer) { root };
            var remainingPhotos = new HashSet<string>(snapshot.Photos.Select(photo => photo.Path), PathComparer);
            var entries = folderEntries[root];
            var selected = selectedFolder;
            bool selectedHere = PathComparer.Equals(selected?.Root, root);
            changingFolders = true;
            var changed = new List<FolderEntry>();
            foreach (var (path, entry) in entries.ToArray())
            {
                if (!remainingFolders.Contains(path))
                {
                    HideFolder(entry);
                    if (entry.Parent is { } parent) changed.Add(parent);
                    entries.Remove(path);
                    continue;
                }
                foreach (string missing in entry.Photos.Keys.Where(path => !remainingPhotos.Contains(path)).ToArray())
                {
                    entry.Photos.Remove(missing);
                    if (entry.Photos.Count == 0) changed.Add(entry);
                }
            }
            foreach (var entry in changed) PruneEmptyBranch(entry);
            changingFolders = false;

            RefreshTagChoices();
            if (HasOrganizerSelection) RefreshOrganizerGallery();
            if (selectedHere)
            {
                while (selected is { IsInFolderTree: false }) selected = selected.Parent;
                selected = selected is not null && CanView(selected) ? selected : publicFolders.FirstOrDefault();
                if (!ReferenceEquals(selected, selectedFolder))
                {
                    if (selected is null) ClearFolderSelection();
                    else { SelectEntry(selected); SaveSelection(); }
                }
                else if (selected is not null && tileIndexes.Keys.Any(path => !remainingPhotos.Contains(path)))
                    ShowFolder(selected);
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    internal void ThumbnailReady()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ThumbnailReady");
        try
        {
            if (!firstTile.IsRunning || firstTileQueued) return;
            firstTileQueued = true;
            CompositionTarget.Rendering += FirstTileFrame;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void FirstTileFrame(object? sender, EventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("FirstTileFrame");
        try
        {
            CompositionTarget.Rendering -= FirstTileFrame;
            firstTileQueued = false;
            firstTile.Stop();
            AddDetail($"First thumbnail reached a WPF render pass after {firstTile.Elapsed.TotalMilliseconds:F0} ms.");
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async void OpenPhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("OpenPhoto");
        try
        {
            if (sender is not Button { DataContext: Photo photo } tile ||
                (!protectedUnlocked && IsProtected(photo.Folder))) return;
            if (tile is PhotoTile photoTile) SelectGalleryTile(photoTile, photo);
            viewerPhotos = rows.Where(row => row.Tiles is not null).SelectMany(row => row.Tiles!).OfType<Photo>().ToArray();
            viewerIndex = Array.FindIndex(viewerPhotos, item => PathComparer.Equals(item.Path, photo.Path));
            if (viewerIndex < 0) return;

            opener = tile;
            Viewer.Visibility = Visibility.Visible;
            PhotoRows.IsEnabled = false;
            FolderList.IsEnabled = false;
            ProtectedFolderList.IsEnabled = false;
            OrganizerPane.IsEnabled = false;
            BackButton.Focus();
            await ShowViewerPhoto();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async void PreviousPhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("PreviousPhoto");
        try
        {
            await MoveViewer(-1);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async void NextPhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("NextPhoto");
        try
        {
            await MoveViewer(1);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async Task MoveViewer(int offset)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("MoveViewer");
        try
        {
            int target = viewerIndex + offset;
            if (Viewer.Visibility != Visibility.Visible || target < 0 || target >= viewerPhotos.Length) return;
            viewerIndex = target;
            await ShowViewerPhoto();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async Task ShowViewerPhoto()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ShowViewerPhoto");
        try
        {
            Photo photo = viewerPhotos[viewerIndex];
            if (selectedFolder is { } selected && folderEntries[selected.Root].TryGetValue(photo.Folder, out var folder))
                ExpandFolderAncestors(folder);
            else if (FindMediaFolder(photo.Path) is { } albumFolder)
                ExpandFolderAncestors(albumFolder);
            preview?.Cancel();
            CloseVideo();
            PreviousPhotoButton.IsEnabled = viewerIndex > 0;
            NextPhotoButton.IsEnabled = viewerIndex < viewerPhotos.Length - 1;
            ViewerTitle.Text = photo.Name;
            UpdateFavoriteButton(photo);
            ViewerTitle.ToolTip = photo.Path;
            SyncFilmstrip();
            ViewerAlbums.Text = "";
            ViewerTags.ItemsSource = null;
            ViewerNoTags.Visibility = Visibility.Collapsed;
            ResetViewerTagEditor();
            _ = RefreshViewerOrganizer(photo.Path);
            LargePhoto.Source = null;
            LargePhoto.LayoutTransform = RotationTransform(ManualRotation(photo.Path));
            _ = RefreshViewerFileDetails(photo);
            if (photo.IsVideo)
            {
                OpenVideo(photo.Path);
                return;
            }

            ViewerStatus.Text = "Opening photo…";
            using var source = new CancellationTokenSource();
            preview = source;
            try
            {
                await previewSlot.WaitAsync(source.Token);
                try
                {
                    var image = await Task.Run(() => PhotoImaging.Decode(photo.Path, 2400), source.Token);
                    if (source.IsCancellationRequested) return;
                    LargePhoto.Source = image;
                    ViewerStatus.Text = "";
                }
                finally { previewSlot.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (PhotoImaging.IsImageError(error))
            {
                if (!source.IsCancellationRequested)
                    ViewerStatus.Text = $"{photo.Path}\nCould not open the photo. {error.Message}";
            }
            finally
            {
                if (ReferenceEquals(preview, source)) preview = null;
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("OnPreviewKeyDown");
        try
        {
            if (Viewer.Visibility != Visibility.Visible) return;
            if (ViewerTagInput.IsKeyboardFocusWithin)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    ResetViewerTagEditor();
                    ShowAddViewerTag.Focus();
                }
                return;
            }
            switch (e.Key)
            {
                case Key.Escape:
                    e.Handled = true;
                    ClosePhoto(sender, e);
                    break;
                case Key.Left:
                case Key.Right:
                    if (VideoSeekBar.IsKeyboardFocusWithin) break;
                    e.Handled = true;
                    await MoveViewer(e.Key == Key.Left ? -1 : 1);
                    break;
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ClosePhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ClosePhoto");
        try
        {
            preview?.Cancel();
            CloseVideo();
            viewerPhotos = [];
            ViewerFilmstrip.ItemsSource = null;
            Viewer.Visibility = Visibility.Collapsed;
            LargePhoto.Source = null;
            PhotoRows.IsEnabled = true;
            FolderList.IsEnabled = true;
            ProtectedFolderList.IsEnabled = true;
            OrganizerPane.IsEnabled = true;
            if (opener?.IsVisible == true) opener.Focus();
            opener = null;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void AddDetail(string message)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("AddDetail");
        try
        {
            if (details.Count == 100) details.Dequeue();
            details.Enqueue(message);
            DetailsButton.IsEnabled = true;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void Report(string context, Exception error)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Report");
        try
        {
            trace?.Fail(error);
            Status.Text = $"{context}. {error.Message}";
            AddDetail($"{context}\n{error}");
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ShowDetails(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ShowDetails");
        try
        {
            var text = new TextBox
            {
                Text = string.Join("\n\n", details), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12)
            };
            new Window
            {
                Owner = this, Title = "MickCasa scan details", Width = 740, Height = 420,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = text
            }.Show();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("OnClosing");
        try
        {
            if (closeReady) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            ApplyPendingGalleryLayout();
            UpdateScanControls();
            preview?.Cancel();
            CloseVideo();
            scanning?.Cancel();
            await addFolders;
            await photoAction;
            await scan;
            await save;
            CompositionTarget.Rendering -= FirstTileFrame;
            closeReady = true;
            // Queue the second Close after this Closing event returns.
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
}

