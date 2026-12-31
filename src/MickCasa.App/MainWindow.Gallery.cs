using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MickCasa.Catalog;

namespace MickCasa.App;

public partial class MainWindow
{
    private readonly DispatcherTimer galleryLayoutTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private bool galleryInitialized;
    private bool pendingThumbnailSize;
    private PhotoTile? selectedTile;
    private string? selectedTilePath;
    private string GalleryModePath => Path.Combine(CatalogDirectory, "gallery-mode.txt");

    private void InitializeGallery()
    {
        try
        {
            var preferences = File.ReadAllLines(GalleryModePath);
            if (preferences.FirstOrDefault() == "Compact") GalleryMode.SelectedIndex = 0;
            GalleryDates.IsChecked = preferences.Skip(1).FirstOrDefault() == "Dates";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }

        ApplyThumbnailSize(ReadThumbnailSize());
        galleryLayoutTimer.Tick += (_, _) => ApplyPendingGalleryLayout();
        galleryInitialized = true;
    }

    private void ApplyThumbnailSize(string size)
    {
        thumbnailSize = size;
        GallerySize.Value = size switch
        {
            "Small" => 128,
            "Medium" => 185,
            "Large" => 240,
            _ => int.TryParse(size, CultureInfo.InvariantCulture, out int value) ? value : 185
        };
        pendingThumbnailSize = false;
        LayoutGallery();
    }

    private void GallerySizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!galleryInitialized) return;
        pendingThumbnailSize = true;
        QueueGalleryLayout();
    }

    private void GalleryWidthChanged(object sender, SizeChangedEventArgs e)
    {
        if (galleryInitialized && e.WidthChanged) QueueGalleryLayout();
    }

    private void GalleryModeChanged(object sender, RoutedEventArgs e)
    {
        if (!galleryInitialized) return;
        LayoutGallery();
        try
        {
            Directory.CreateDirectory(CatalogDirectory);
            File.WriteAllLines(GalleryModePath,
                [GalleryMode.SelectedIndex == 0 ? "Compact" : "Detailed", GalleryDates.IsChecked == true ? "Dates" : ""]);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report("Could not save the gallery mode", error);
        }
    }

    private void QueueGalleryLayout()
    {
        galleryLayoutTimer.Stop();
        galleryLayoutTimer.Start();
    }

    private void ApplyPendingGalleryLayout()
    {
        galleryLayoutTimer.Stop();
        if (pendingThumbnailSize)
            ChangeThumbnailSize(Math.Round(GallerySize.Value).ToString(CultureInfo.InvariantCulture));
        else LayoutGallery();
    }

    private void LayoutGallery()
    {
        bool compact = GalleryMode.SelectedIndex == 0;
        bool dates = !compact && GalleryDates.IsChecked == true;
        double size = GallerySize.Value;
        double padding = compact ? 4 : 8;
        Resources["ThumbnailCaptionVisibility"] = compact ? Visibility.Collapsed : Visibility.Visible;
        Resources["ThumbnailDateVisibility"] = dates ? Visibility.Visible : Visibility.Collapsed;
        GalleryDates.IsEnabled = !compact;
        Resources["ThumbnailMargin"] = new Thickness(padding / 2);
        Resources["ThumbnailHeight"] = size * 0.74 + (compact ? 0 : dates ? 38 : 23);
        int count = Math.Max(1, (int)Math.Floor(Math.Max(0, PhotoRows.ActualWidth - 18) / (size + padding)));
        if (columns == count) return;

        // Repack existing rows without walking the catalog or decoding off-screen tiles.
        var items = rows.Where(row => row.Tiles is not null).SelectMany(row => row.Tiles!).OfType<Photo>().ToArray();
        columns = count;
        Resources["ThumbnailColumns"] = columns;
        tileIndexes.Clear();
        galleryGroups.Clear();
        rows.Clear();
        foreach (var item in items) SetTile(item);
    }

    internal bool IsGallerySelected(string path) => PathComparer.Equals(selectedTilePath, path);

    internal void SelectGalleryTile(PhotoTile tile, Photo item)
    {
        if (selectedTile is { } previous) previous.IsGallerySelected = false;
        selectedTile = tile;
        selectedTilePath = item.Path;
        tile.IsGallerySelected = true;
    }

    internal void SyncGalleryTile(PhotoTile tile, Photo item)
    {
        tile.IsGallerySelected = IsGallerySelected(item.Path);
        if (tile.IsGallerySelected) selectedTile = tile;
    }
}
