using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using MickCasa.App;
using MickCasa.Catalog;

internal static class WindowCheck
{
    public static void Run(string fixture, bool restore)
    {
        string root = Path.Combine(fixture, "Photos");
        string data = Path.Combine(fixture, "WindowData");
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        Environment.SetEnvironmentVariable("MICKCASA_DATA_DIR", data);
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (!restore)
                {
                    if (Directory.Exists(data)) throw new IOException("Use a fresh fixture for a cold window check.");
                    string other = Directory.CreateDirectory(Path.Combine(fixture, "Secondary")).FullName;
                    Directory.CreateDirectory(Path.Combine(root, "Nested", "Deeper"));
                    string branchLeaf = Directory.CreateDirectory(Path.Combine(root, "Branch", "Leaf")).FullName;
                    File.Copy(Path.Combine(root, "Nested", "Oriented.jpg"), Path.Combine(branchLeaf, "Only.jpg"));
                    var catalog = new PhotoCatalog(data);
                    catalog.SaveSelection(root, root);
                    catalog.AddRoots([root, other]);
                }
                var app = new App();
                app.InitializeComponent();
                app.StartupUri = new Uri("/MickCasa.App;component/MainWindow.xaml", UriKind.Relative);
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        var window = await WaitFor(() => app.MainWindow as MainWindow, "main window");
                        await Exercise(window, restore);
                        window.Close();
                    }
                    catch (Exception error)
                    {
                        failure = error;
                        app.Shutdown(1);
                    }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(4))) throw new TimeoutException("WPF check did not exit.");
        if (failure is not null) throw new InvalidOperationException("WPF check failed", failure);
    }

    private static async Task Exercise(MainWindow window, bool restore)
    {
        var scan = Named<Button>(window, "ScanButton");
        var folderTitle = Named<TextBlock>(window, "FolderTitle");
        var selector = Named<TreeView>(window, "FolderList");
        var grid = Named<ListBox>(window, "PhotoRows");
        var status = Named<TextBlock>(window, "Status");
        await WaitFor(() => scan.IsEnabled ? scan : null, "catalog initialization");
        Require(selector.Items.Count == (restore ? 1 : 0), "Only tracked roots with media appear in the tree.");
        if (restore)
        {
            var splitter = Named<GridSplitter>(window, "FolderPaneSplitter");
            var folderColumn = (ColumnDefinition)window.FindName("FolderPaneColumn");
            double originalWidth = folderColumn.ActualWidth;
            splitter.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            splitter.RaiseEvent(new DragDeltaEventArgs(50, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            splitter.RaiseEvent(new DragCompletedEventArgs(50, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            window.UpdateLayout();
            Require(Math.Abs(folderColumn.ActualWidth - originalWidth - 50) < 1, "The splitter resizes the folder pane.");
            var cachedTile = await WaitFor(() => ReadyTile(grid), "cached subfolder thumbnail");
            var caption = Descendants<TextBlock>(cachedTile).Single(text => text.Text == "Oriented.jpg");
            Require(Equals(cachedTile.Background, Brushes.Transparent) &&
                Equals(caption.Foreground, window.FindResource("Muted")), "Thumbnail has a transparent background and muted caption.");
            var inspectSettings = window.Dispatcher.InvokeAsync(() =>
            {
                var settings = window.OwnedWindows.OfType<SettingsWindow>().Single();
                try
                {
                    var tracked = Named<ListBox>(settings, "TrackedFolders");
                    Require(tracked.Items.Count == 2 && Named<Button>(settings, "AddButton").IsEnabled,
                        "Settings lists both tracked roots and offers to add folders.");
                    tracked.SelectedIndex = 1;
                    Click(Named<Button>(settings, "RemoveButton"));
                    Require(tracked.Items.Count == 1, "Remove stages the selected folder for removal.");
                    Require(Named<ComboBox>(settings, "ThumbnailSize").Items.Count >= 3, "Thumbnail size is available in Settings.");
                    Require(Named<CheckBox>(settings, "CodeTraceToggle").IsChecked == CodeTrace.ReadSetting(
                        Environment.GetEnvironmentVariable("MICKCASA_DATA_DIR")!), "Settings shows the saved Code trace state.");
                    string fullBuild = Named<TextBox>(settings, "FullBuild").Text;
                    var identifier = fullBuild.Split('+', 2);
                    Require(identifier.Length == 2 && identifier[1].Split('.').Length == 3 &&
                        window.Title == $"MickCasa {identifier[0]} · Build {identifier[1].Split('.', 2)[0]}",
                        "Settings shows the full identifier and the title shows the build number.");
                }
                finally { settings.Close(); }
            });
            Click(Named<Button>(window, "SettingsButton"));
            await inspectSettings;
            Require(selector.Items.Count == 1, "Closing Settings preserves the filtered folder tree.");
            var folders = Descendants<TextBlock>(selector).ToDictionary(text => text.Text);
            Require(Equals(folders["Photos"].Foreground, window.FindResource("Ink")),
                "Unselected folder labels use light text.");
            Require(Equals(folders["Nested"].Foreground, window.FindResource("Accent")) &&
                Equals(folders["Nested"].Background, window.FindResource("Surface")),
                "Selected folder labels use light accent text on a dark background.");
            Require(folderTitle.Text == "Nested" && status.Text.Contains("Cached catalog loaded"), "Restart restored the last visited subfolder from cache.");
            var photoMenu = cachedTile.ContextMenu;
            photoMenu.PlacementTarget = cachedTile;
            photoMenu.IsOpen = true;
            var actions = photoMenu.Items.OfType<MenuItem>().ToArray();
            Require(actions.Select(item => item.Header).SequenceEqual(new[] { "Add to album…", "Edit tags…",
                actions[2].Header, "Move…", "Copy…", "Send…", "Open in File Explorer", "Delete…" }) &&
                actions[2].Header is "Add to favorites" or "Remove from favorites" && cachedTile.IsGallerySelected &&
                actions.All(item => item.IsEnabled && Equals(item.Foreground, SystemColors.MenuTextBrush)),
                "The photo context menu contains the organizer and file actions with readable labels.");
            var portrait = (Photo)cachedTile.DataContext;
            var addAlbum = FillOrganizer(window, "Add to album", "Fixture album");
            actions[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await addAlbum;
            photoMenu.IsOpen = false;
            var albumList = Named<ListBox>(window, "AlbumList");
            var album = await WaitFor(() => albumList.Items.OfType<Album>().FirstOrDefault(item => item.Name == "Fixture album"),
                "album added from the tile menu");
            albumList.SelectedItem = album;
            await WaitFor(() => folderTitle.Text == album.Name ? ReadyTile(grid) : null, "album gallery");
            var database = new PhotoCatalog(Environment.GetEnvironmentVariable("MICKCASA_DATA_DIR")!);
            Require(database.ReadAlbumPaths(album.Id).SequenceEqual(new[] { portrait.Path }), "Album membership persisted.");
            var rootRow = await WaitFor(() => selector.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem, "root folder");
            rootRow.IsExpanded = true;
            var nestedRow = await WaitFor(() => Descendants<TreeViewItem>(rootRow)
                .FirstOrDefault(item => Equals(item.ToolTip, portrait.Folder)), "nested folder");
            nestedRow.IsSelected = true;
            cachedTile = await WaitFor(() => ReadyTile(grid), "nested photo after leaving album");
            Click(cachedTile);
            var info = Named<Border>(window, "ViewerInfoPanel");
            Require(!info.IsVisible, "The photo opens with the information panel collapsed.");
            var more = Named<Button>(window, "MoreViewerButton");
            Click(more);
            Require(more.ContextMenu.IsOpen, "More opens the viewer action menu.");
            var filmstripOption = more.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Show filmstrip"));
            filmstripOption.IsChecked = true;
            filmstripOption.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            more.ContextMenu.IsOpen = false;
            var filmstrip = Named<ListBox>(window, "ViewerFilmstrip");
            Require(filmstrip.IsVisible && filmstrip.Items.Count == 1 && filmstrip.SelectedIndex == 0,
                "The optional filmstrip shows the current gallery and item.");
            filmstripOption.IsChecked = false;
            filmstripOption.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Click(Named<Button>(window, "ViewerInfoButton"));
            Require(info.IsVisible, "Info opens the information panel.");
            var infoSplitter = Named<GridSplitter>(window, "ViewerInfoSplitter");
            window.UpdateLayout();
            double originalInfoWidth = info.ActualWidth;
            infoSplitter.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            infoSplitter.RaiseEvent(new DragDeltaEventArgs(-48, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            infoSplitter.RaiseEvent(new DragCompletedEventArgs(-48, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            window.UpdateLayout();
            Require(Math.Abs(info.ActualWidth - originalInfoWidth - 48) < 1, "The information panel can be resized.");
            var fields = Named<ItemsControl>(window, "ViewerFileDetails");
            await WaitFor(() => Descendants<TextBlock>(fields)
                .Any(field => field.Text == "320 × 200") ? fields : null, "original photo dimensions");
            Require(Descendants<TextBlock>(fields).Any(field => field.Text != $"{portrait.Length:N0} bytes" &&
                Equals(field.ToolTip, $"{portrait.Length:N0} bytes")), "File size is shortened and the tooltip gives exact bytes.");
            Require(Descendants<TextBlock>(fields).Any(field => field.Text == "File modified") &&
                Descendants<TextBlock>(fields).Any(field => field.Text == "—"), "File modified is separate from missing capture metadata.");
            var favoriteButton = Named<Button>(window, "FavoriteButton");
            if (Equals(favoriteButton.Content, "☆")) Click(favoriteButton);
            await WaitFor(() => Equals(favoriteButton.Content, "★") ? favoriteButton : null, "favorite saved");
            var editTags = EditFixtureTags(window);
            var tagsAction = more.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Edit tags…"));
            tagsAction.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await editTags;
            await WaitFor(() => database.ReadTags(portrait.Path).SequenceEqual(new[] { "Family", "Vacation" })
                ? info : null, "tags saved and deduplicated");
            var viewerAlbums = Named<TextBlock>(window, "ViewerAlbums");
            var viewerTags = Named<ItemsControl>(window, "ViewerTags");
            var showAddTag = Named<Button>(window, "ShowAddViewerTag");
            await WaitFor(() => showAddTag.IsEnabled ? showAddTag : null, "tag editor ready");
            Click(showAddTag);
            Named<TextBox>(window, "ViewerTagInput").Text = "Inline fixture tag";
            Click(Named<Button>(window, "SaveViewerTag"));
            var removeInline = await WaitFor(() => Descendants<Button>(viewerTags)
                .FirstOrDefault(button => button.IsEnabled && Equals(button.Content, "×") && Equals(button.DataContext, "Inline fixture tag")),
                "inline tag added");
            Click(removeInline);
            await WaitFor(() => !viewerTags.Items.Contains("Inline fixture tag") ? viewerTags : null, "inline tag removed");
            var vacationButton = await WaitFor(() => viewerAlbums.Text.Contains("Fixture album")
                ? Descendants<Button>(viewerTags).FirstOrDefault(button => Equals(button.Content, "Vacation")) : null,
                "album membership and tag buttons shown in viewer");
            Require(!Named<Button>(window, "PreviousPhotoButton").IsEnabled &&
                !Named<Button>(window, "NextPhotoButton").IsEnabled, "A one-photo folder has no neighbors.");
            Click(vacationButton);
            var taggedTile = await WaitFor(() => folderTitle.Text == "Vacation" ? ReadyTile(grid) : null,
                "matching photo in tag gallery");
            Require(((Photo)taggedTile.DataContext).Path == portrait.Path, "Tag gallery shows the tagged photo.");
            var library = Named<ListBox>(window, "LibraryList");
            library.SelectedIndex = 2;
            await WaitFor(() => folderTitle.Text == "Favorites" && ReadyTile(grid)?.DataContext is Photo item &&
                item.Path == portrait.Path ? library : null, "favorite in Library");
            var mode = Named<ComboBox>(window, "GalleryMode");
            mode.SelectedIndex = 0;
            var compactTile = await WaitFor(() => ReadyTile(grid), "compact thumbnail");
            Require(Descendants<TextBlock>(compactTile).Single(text => text.Text == "Oriented.jpg").Visibility == Visibility.Collapsed,
                "Compact mode hides filenames.");
            var slider = Named<Slider>(window, "GallerySize");
            double oldHeight = (double)window.FindResource("ThumbnailHeight");
            double previousSize = slider.Value;
            slider.Value = previousSize < 220 ? 244 : 136;
            await WaitFor(() => Math.Abs((double)window.FindResource("ThumbnailHeight") - oldHeight) > 10 ? slider : null,
                "slider resized thumbnails");
            slider.Value = previousSize;
            mode.SelectedIndex = 1;
            nestedRow.IsSelected = true;
            await ExerciseProtection(window, selector, folderTitle);
            await PrintDetails(window);
            return;
        }

        var elapsed = Stopwatch.StartNew();
        Click(scan);
        await WaitFor(() => ReadyTile(grid), "first decoded thumbnail");
        Console.WriteLine($"First decoded tile observed {elapsed.Elapsed.TotalMilliseconds:F0} ms after Rescan.");
        var scroll = await WaitFor(() => Descendants<ScrollViewer>(grid).FirstOrDefault(v => v.ScrollableHeight > 600),
            "scrollable grid");
        Require(scan.Content as string == "Cancel scan", "The cold scan is still active.");
        int realized = Descendants<PhotoTile>(grid).Count();
        int rowCount = grid.Items.Count;
        var interaction = Stopwatch.StartNew();
        scroll.ScrollToVerticalOffset(600);
        await WaitFor(() => scroll.VerticalOffset >= 590 ? scroll : null, "scroll offset");
        var tile = await WaitFor(() => ReadyTile(grid, insideViewport: true), "decoded tile after scrolling");
        double browseOffset = scroll.VerticalOffset;
        Console.WriteLine($"Scrolled and found a decoded tile in {interaction.Elapsed.TotalMilliseconds:F0} ms during scan. Realized {realized} tile controls for {rowCount} rows at sample time.");
        interaction.Restart();
        Click(tile);
        var large = Named<Image>(window, "LargePhoto");
        await WaitFor(() => large.Source, "large photo");
        var title = Named<TextBlock>(window, "ViewerTitle");
        string opened = title.Text;
        var previous = Named<Button>(window, "PreviousPhotoButton");
        Require(previous.IsEnabled, "A photo opened after scrolling has a previous photo.");
        Click(previous);
        Require(title.Text != opened, "Previous opened another photo in the viewer.");
        await WaitFor(() => large.Source, "previous full-size photo");
        Click(Named<Button>(window, "NextPhotoButton"));
        Require(title.Text == opened, "Next returned to the original photo.");
        await WaitFor(() => large.Source, "original full-size photo");
        Console.WriteLine($"Opened a large photo in {interaction.Elapsed.TotalMilliseconds:F0} ms during scan.");
        Click(Named<Button>(window, "BackButton"));
        Require(Math.Abs(scroll.VerticalOffset - browseOffset) < 12,
            $"The viewer preserved browsing position ({browseOffset:F0} to {scroll.VerticalOffset:F0}).");
        Require(scan.Content as string == "Cancel scan", "Still scanning while switching folders.");
        var branch = await WaitFor(() => selector.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem, "scan root");
        branch.IsExpanded = true;
        var nested = await WaitFor(() => Descendants<TreeViewItem>(branch)
                .FirstOrDefault(item => item.ToolTip is string path && Path.GetFileName(path) == "Nested"),
            "nested folder discovery");
        var rootMenu = await WaitFor(() => branch.ContextMenu, "root folder menu");
        var nestedMenu = await WaitFor(() => nested.ContextMenu, "nested folder menu");
        Require(!ReferenceEquals(rootMenu, nestedMenu) &&
            nestedMenu.Items.OfType<MenuItem>().Single().Header as string == "Open in File Explorer",
            "Folder rows have their own Explorer menu.");
        interaction.Restart();
        nested.IsSelected = true;
        Require(folderTitle.Text == "Nested", "Nested folder selected.");
        Console.WriteLine($"Switched folders in {interaction.Elapsed.TotalMilliseconds:F0} ms during scan.");
        await WaitFor(() => status.Text.StartsWith("Scan complete", StringComparison.Ordinal) ? status : null,
            "scan completion");
        await WaitFor(() => ReadyTile(grid), "nested thumbnail");
        nested.IsExpanded = true;
        Require(nested.Items.Count == 0 && selector.Items.Count == 1, "Empty subfolders and tracked roots stay hidden.");
        var ancestor = await WaitFor(() => Descendants<TreeViewItem>(branch)
            .FirstOrDefault(item => item.ToolTip is string path && Path.GetFileName(path) == "Branch"),
            "ancestor without direct media");
        Require(ancestor.Items.Count == 1, "An ancestor remains visible when its child contains media.");
        branch.IsSelected = true;
        branch.IsExpanded = false;
        grid.ScrollIntoView(grid.Items[grid.Items.Count - 2]);
        await WaitFor(() => Descendants<TextBlock>(grid)
            .FirstOrDefault(text => text.IsVisible && text.Name == "GroupHeading" && text.Text == "Nested"),
            "visible heading for the descendant folder group");
        grid.ScrollIntoView(grid.Items[grid.Items.Count - 1]);
        var nestedTile = await WaitFor(() => Descendants<PhotoTile>(grid)
            .FirstOrDefault(candidate => candidate.DataContext is Photo { Name: "Oriented.jpg" }),
            "descendant photo in the root gallery");
        Click(nestedTile);
        Require(branch.IsExpanded && branch.IsSelected, "Opening the descendant expands its tree path and preserves the root selection.");
        Click(Named<Button>(window, "BackButton"));
        nested.IsSelected = true;
        Require(status.Text.Contains("1 failed"), "Corrupt photo is visible in scan status.");
        Console.WriteLine(status.Text);
        var leaf = await WaitFor(() =>
        {
            ancestor.IsExpanded = true;
            return ancestor.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;
        }, "media leaf");
        File.Delete(Path.Combine((string)leaf.ToolTip, "Only.jpg"));
        Click(scan);
        await WaitFor(() => status.Text.StartsWith("Scan complete", StringComparison.Ordinal) &&
            branch.Items.Count == 1 ? status : null, "empty branch removed after Rescan");
        await PrintDetails(window);
    }

    private static async Task FillOrganizer(MainWindow window, string title, string value)
    {
        var dialog = await WaitFor(() => window.OwnedWindows.OfType<Window>().FirstOrDefault(child => child.Title == title && child.IsVisible),
            title);
        if (title == "Add to album") Descendants<ComboBox>(dialog).Single().Text = value;
        else Descendants<TextBox>(dialog).Single().Text = value;
        Click(Descendants<Button>(dialog).Single(button => button.IsDefault));
    }

    private static async Task EditFixtureTags(MainWindow window)
    {
        var dialog = await WaitFor(() => window.OwnedWindows.OfType<EditTagsWindow>().FirstOrDefault(child => child.IsVisible),
            "Edit tags dialog");
        var assigned = Named<ListBox>(dialog, "AssignedTags");
        var remove = Named<Button>(dialog, "RemoveTagButton");
        var input = Named<ComboBox>(dialog, "TagInput");
        assigned.SelectAll();
        Click(remove);
        foreach (string tag in new[] { "Family", "Vacation", "family", "Remove me" })
        {
            input.Text = tag;
            Click(Named<Button>(dialog, "AddTagButton"));
        }
        Click(remove);
        Require(assigned.Items.Cast<string>().SequenceEqual(new[] { "Family", "Vacation" }), "Tags were added, deduplicated, and removed.");
        Click(Descendants<Button>(dialog).Single(button => button.IsDefault));
    }

    private static async Task PrintDetails(MainWindow window)
    {
        Click(Named<Button>(window, "DetailsButton"));
        var details = await WaitFor(() => window.OwnedWindows.OfType<Window>().SingleOrDefault(), "diagnostics window");
        Console.WriteLine(((TextBox)details.Content).Text);
        details.Close();
    }

    private static async Task ExerciseProtection(MainWindow window, TreeView publicTree, TextBlock folderTitle)
    {
        var manage = Named<Button>(window, "ProtectFolderButton");
        var toggle = Named<Button>(window, "ProtectionLockButton");
        var protectedTree = Named<TreeView>(window, "ProtectedFolderList");
        await EnterProtectionPassword(window, manage, create: true);
        Require(protectedTree.Visibility == Visibility.Collapsed && folderTitle.Text != "Nested",
            "Protecting a selected folder locks it and removes it from the gallery.");
        Require(Descendants<TextBlock>(publicTree).All(text => text.Text != "Nested"),
            "The public tree hides the protected folder.");
        await EnterProtectionPassword(window, toggle, create: false);
        Require(protectedTree.Items.Count == 1 && folderTitle.Text == "Nested",
            "Unlock shows the protected folder in its own tree.");
        Click(toggle);
        Require(protectedTree.Items.Count == 0 && folderTitle.Text != "Nested",
            "Lock hides the protected tree and clears its selection.");
        await EnterProtectionPassword(window, toggle, create: false);
        Click(manage);
        Require(folderTitle.Text == "Nested" && !toggle.IsEnabled, "Unprotect returns the folder to the public tree.");
    }

    private static async Task EnterProtectionPassword(MainWindow window, Button action, bool create)
    {
        var respond = window.Dispatcher.InvokeAsync(() =>
        {
            var dialog = window.OwnedWindows.OfType<ProtectionPasswordWindow>().Single();
            try
            {
                Named<PasswordBox>(dialog, "PasswordInput").Password = "MickCasa fixture password";
                if (create) Named<PasswordBox>(dialog, "RepeatInput").Password = "MickCasa fixture password";
                Click(Named<Button>(dialog, "ConfirmButton"));
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        });
        Click(action);
        await respond;
    }

    private static PhotoTile? ReadyTile(ListBox grid, bool insideViewport = false) =>
        Descendants<PhotoTile>(grid).FirstOrDefault(tile =>
        {
            if (!tile.IsVisible || !Descendants<Image>(tile).Any(image => image.Source is not null)) return false;
            if (!insideViewport) return true;
            var bounds = tile.TransformToAncestor(grid).TransformBounds(new Rect(tile.RenderSize));
            return bounds.Top >= 0 && bounds.Bottom <= grid.ActualHeight;
        });

    private static T Named<T>(FrameworkElement element, string name) where T : FrameworkElement =>
        element.FindName(name) as T ?? throw new InvalidOperationException($"Missing control {name}");

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task<T> WaitFor<T>(Func<T?> read, string description) where T : class
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromMinutes(3))
        {
            if (read() is { } value) return value;
            await Task.Delay(20);
        }
        throw new TimeoutException($"Waiting for {description}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

