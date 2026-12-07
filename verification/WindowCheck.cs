using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        Require(selector.Items.Count == 2, "Both scan roots are present in the tree.");
        if (restore)
        {
            var cachedTile = await WaitFor(() => ReadyTile(grid), "cached subfolder thumbnail");
            var caption = Descendants<TextBlock>(cachedTile).Single(text => text.Text == "Oriented.jpg");
            Require(Equals(cachedTile.Background, window.FindResource("Surface")) &&
                Equals(caption.Foreground, window.FindResource("Ink")), "Thumbnail caption uses light text on the dark tile.");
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
                    Require(Named<ComboBox>(settings, "ThumbnailSize").Items.Count == 3, "Thumbnail size is available in Settings.");
                    Require(Named<CheckBox>(settings, "CodeTraceToggle").IsChecked == CodeTrace.ReadSetting(
                        Environment.GetEnvironmentVariable("MICKCASA_DATA_DIR")!), "Settings shows the saved Code trace state.");
                }
                finally { settings.Close(); }
            });
            Click(Named<Button>(window, "SettingsButton"));
            await inspectSettings;
            Require(selector.Items.Count == 2, "Closing Settings without saving preserves the tracked folders.");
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
            Require(actions.Select(item => item.Header).SequenceEqual(new[] { "Move…", "Copy…", "Send…", "Open in File Explorer", "Delete…" }) &&
                actions.All(item => item.IsEnabled && Equals(item.Foreground, SystemColors.MenuTextBrush)),
                "The photo context menu contains all four actions with readable labels.");
            photoMenu.IsOpen = false;
            Click(cachedTile);
            Require(!Named<Button>(window, "PreviousPhotoButton").IsEnabled &&
                !Named<Button>(window, "NextPhotoButton").IsEnabled, "A one-photo folder has no neighbors.");
            Click(Named<Button>(window, "BackButton"));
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
        Require(Math.Abs(scroll.VerticalOffset - 600) < 12, "The viewer preserved browsing position.");
        Require(scan.Content as string == "Cancel scan", "Still scanning while switching folders.");
        var branch = await WaitFor(() => selector.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem, "scan root");
        branch.IsExpanded = true;
        var nested = await WaitFor(() => branch.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem,
            "nested folder discovery");
        interaction.Restart();
        nested.IsSelected = true;
        Require(folderTitle.Text == "Nested", "Nested folder selected.");
        Console.WriteLine($"Switched folders in {interaction.Elapsed.TotalMilliseconds:F0} ms during scan.");
        await WaitFor(() => status.Text.StartsWith("Scan complete", StringComparison.Ordinal) ? status : null,
            "scan completion");
        await WaitFor(() => ReadyTile(grid), "nested thumbnail");
        nested.IsExpanded = true;
        await WaitFor(() => nested.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem,
            "grandchild folder beneath Nested");
        Require(status.Text.Contains("1 failed"), "Corrupt photo is visible in scan status.");
        Console.WriteLine(status.Text);
        await PrintDetails(window);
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

