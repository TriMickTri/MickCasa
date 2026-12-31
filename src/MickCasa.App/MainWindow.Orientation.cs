using System.Windows;
using System.Windows.Media;
using Microsoft.Data.Sqlite;

namespace MickCasa.App;

public partial class MainWindow
{
    private Dictionary<string, int> rotations = new(PathComparer);

    internal int ManualRotation(string path) => rotations.GetValueOrDefault(path);

    internal static Transform RotationTransform(int degrees) =>
        degrees % 360 == 0 ? Transform.Identity : new RotateTransform(degrees % 360);

    private async void RotateViewerItem(object sender, RoutedEventArgs e)
    {
        if (closing || viewerIndex < 0 || viewerIndex >= viewerPhotos.Length) return;
        var item = viewerPhotos[viewerIndex];
        int degrees = (ManualRotation(item.Path) + 90) % 360;
        RotateButton.IsEnabled = false;
        try
        {
            await Task.Run(() => catalog.SaveRotation(item.Path, degrees));
            if (degrees == 0) rotations.Remove(item.Path);
            else rotations[item.Path] = degrees;
            if (closing) return;
            if (tileIndexes.TryGetValue(item.Path, out var slot) && slot.Tiles[slot.Column] is { } tile)
                slot.Tiles[slot.Column] = tile with { };
            if (viewerIndex >= 0 && viewerIndex < viewerPhotos.Length &&
                PathComparer.Equals(viewerPhotos[viewerIndex].Path, item.Path))
            {
                LargePhoto.LayoutTransform = RotationTransform(degrees);
                UpdateVideoRotation();
            }
        }
        catch (SqliteException error) { Report("Could not save the rotation", error); }
        finally { RotateButton.IsEnabled = true; }
    }
}
