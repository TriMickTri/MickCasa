using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MickCasa.Catalog;
using MickCasa.Indexing;

namespace MickCasa.App;

public partial class MainWindow
{
    private int fileDetailsRequest;
    private double viewerInfoWidth = 288;
    private sealed record FileDetail(string Key, string Value, string? Tooltip = null);

    private void OpenViewerMenu(object sender, RoutedEventArgs e)
    {
        var menu = MoreViewerButton.ContextMenu;
        menu.PlacementTarget = MoreViewerButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void ToggleViewerInfo(object sender, RoutedEventArgs e)
    {
        bool show = ViewerInfoPanel.Visibility != Visibility.Visible;
        if (!show && ViewerInfoColumn.ActualWidth >= 224) viewerInfoWidth = ViewerInfoColumn.ActualWidth;
        ViewerInfoColumn.MinWidth = show ? 224 : 0;
        ViewerInfoColumn.Width = new GridLength(show ? viewerInfoWidth : 0);
        ViewerInfoSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ViewerInfoPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ViewerInfoButton.ToolTip = show ? "Hide information" : "Show information";
        if (show && viewerIndex >= 0 && viewerIndex < viewerPhotos.Length)
            _ = RefreshViewerFileDetails(viewerPhotos[viewerIndex]);
    }

    private void ToggleFilmstrip(object sender, RoutedEventArgs e)
    {
        bool show = FilmstripOption.IsChecked;
        ViewerFilmstrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ViewerFilmstrip.ItemsSource = show ? viewerPhotos : null;
        if (show) SyncFilmstrip();
    }

    private void SyncFilmstrip()
    {
        if (ViewerFilmstrip.Visibility != Visibility.Visible) return;
        if (!ReferenceEquals(ViewerFilmstrip.ItemsSource, viewerPhotos)) ViewerFilmstrip.ItemsSource = viewerPhotos;
        ViewerFilmstrip.SelectedIndex = viewerIndex;
        ViewerFilmstrip.ScrollIntoView(viewerPhotos[viewerIndex]);
    }

    private async void OpenFilmstripItem(object sender, RoutedEventArgs e)
    {
        if (sender is not PhotoTile { DataContext: Photo item }) return;
        int index = Array.FindIndex(viewerPhotos, photo => PathComparer.Equals(photo.Path, item.Path));
        if (index >= 0 && index != viewerIndex) await MoveViewer(index - viewerIndex);
    }

    private async Task RefreshViewerFileDetails(Photo item)
    {
        int request = ++fileDetailsRequest;
        if (ViewerInfoPanel.Visibility != Visibility.Visible) return;
        SetDetails(null);
        var details = item.IsVideo ? null : await Task.Run(() => PhotoDetails.Read(item.Path));
        if (request == fileDetailsRequest && IsViewerItem(item.Path)) SetDetails(details);

        void SetDetails(PhotoDetails? photo)
        {
            string dimensions = photo is { } image ? $"{image.Width:N0} × {image.Height:N0}"
                : item.IsVideo && video is { NaturalVideoWidth: > 0 } player
                    ? $"{player.NaturalVideoWidth:N0} × {player.NaturalVideoHeight:N0}" : "—";
            ViewerFileDetails.ItemsSource = new FileDetail[]
            {
                new("Filename", item.Name),
                new("Date taken", photo?.Taken?.ToString("g") ?? "—"),
                new("File modified", item.ModifiedDate?.ToString("g") ?? "—"),
                new("Dimensions", dimensions),
                new("File size", FormatFileSize(item.Length), item.Length >= 0 ? $"{item.Length:N0} bytes" : null),
                new("Camera", photo?.Camera ?? "—"),
                new("Folder", item.Folder)
            };
        }
    }

    private static string FormatFileSize(long bytes)
    {
        const double kilobyte = 1024;
        if (bytes < 0) return "—";
        if (bytes < kilobyte) return $"{bytes:N0} B";
        if (bytes < kilobyte * kilobyte) return $"{bytes / kilobyte:0.##} KB";
        if (bytes < kilobyte * kilobyte * kilobyte) return $"{bytes / (kilobyte * kilobyte):0.##} MB";
        return $"{bytes / (kilobyte * kilobyte * kilobyte):0.##} GB";
    }
}
