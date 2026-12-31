using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using MickCasa.Catalog;

namespace MickCasa.App;

public partial class MainWindow
{
    private enum LibraryFilter { All, Recent, Favorites }
    private sealed record LibraryView(string Label, LibraryFilter Filter)
    {
        public override string ToString() => Label;
    }

    private static readonly LibraryView[] libraryViews =
    [
        new("All photos and videos", LibraryFilter.All),
        new("Recent", LibraryFilter.Recent),
        new("Favorites", LibraryFilter.Favorites)
    ];

    private readonly HashSet<string> favorites = new(PathComparer);
    private bool savingFavorite;

    private void SelectLibrary(object sender, SelectionChangedEventArgs e)
    {
        if (changingFolders || closing || LibraryList.SelectedItem is not LibraryView) return;
        SelectOrganizerGroup(LibraryList);
        RefreshOrganizerGallery();
    }

    private bool MatchesLibrary(Photo photo, LibraryView view) => view.Filter switch
    {
        LibraryFilter.Recent => photo.Modified >= DateTime.UtcNow.AddDays(-30).Ticks,
        LibraryFilter.Favorites => IsFavorite(photo.Path),
        _ => true
    };

    internal bool IsFavorite(string path) => favorites.Contains(path);

    private void ToggleViewerFavorite(object sender, RoutedEventArgs e)
    {
        if (viewerIndex >= 0 && viewerIndex < viewerPhotos.Length) ToggleFavorite(viewerPhotos[viewerIndex]);
    }

    internal async void ToggleFavorite(Photo item)
    {
        if (closing || savingFavorite || (!protectedUnlocked && IsProtected(item.Folder))) return;
        bool favorite = !IsFavorite(item.Path);
        savingFavorite = true;
        try
        {
            await Task.Run(() => catalog.SetFavorite(item.Path, favorite));
            if (favorite) favorites.Add(item.Path);
            else favorites.Remove(item.Path);
            if (closing) return;
            if (IsViewerItem(item.Path)) UpdateFavoriteButton(item);
            if (LibraryList.SelectedItem is LibraryView { Filter: LibraryFilter.Favorites })
                RefreshOrganizerGallery();
        }
        catch (SqliteException error) { Report("Could not save the favorite", error); }
        finally { savingFavorite = false; }
    }

    private void UpdateFavoriteButton(Photo item)
    {
        bool favorite = IsFavorite(item.Path);
        FavoriteButton.Content = favorite ? "★" : "☆";
        FavoriteButton.ToolTip = favorite ? "Remove from favorites" : "Add to favorites";
        System.Windows.Automation.AutomationProperties.SetName(FavoriteButton, FavoriteButton.ToolTip.ToString());
    }
}
