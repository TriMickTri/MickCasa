using System.Windows;
using System.Windows.Controls;
using MickCasa.Catalog;
using MickCasa.Indexing;

namespace MickCasa.App;

public partial class PhotoTile : Button
{
    public static readonly DependencyProperty IsGallerySelectedProperty = DependencyProperty.Register(
        nameof(IsGallerySelected), typeof(bool), typeof(PhotoTile));

    public bool IsGallerySelected
    {
        get => (bool)GetValue(IsGallerySelectedProperty);
        set => SetValue(IsGallerySelectedProperty, value);
    }

    private static readonly SemaphoreSlim DecodeSlots = new(3);
    private CancellationTokenSource? loading;
    private Photo? menuPhoto;

    public PhotoTile()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("PhotoTile");
        try
        {
            InitializeComponent();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void PhotoMenuOpened(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("PhotoMenuOpened");
        try
        {
            menuPhoto = DataContext as Photo;
            bool enabled = menuPhoto is not null && Window.GetWindow(this) is MainWindow { CanChangePhotos: true };
            foreach (MenuItem item in ContextMenu.Items.OfType<MenuItem>())
                item.IsEnabled = enabled;
            if (menuPhoto is { } photo && Window.GetWindow(this) is MainWindow window)
            {
                window.SelectGalleryTile(this, photo);
                FavoriteAction.Header = window.IsFavorite(photo.Path) ? "Remove from favorites" : "Add to favorites";
                FavoriteAction.IsEnabled = true;
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void ToggleFavorite(object sender, RoutedEventArgs e)
    {
        if (menuPhoto is { } photo && Window.GetWindow(this) is MainWindow window)
            window.ToggleFavorite(photo);
    }

    private void MovePhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("MovePhoto");
        try
        {
            RunAction(PhotoAction.Move);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void AddToAlbum(object sender, RoutedEventArgs e)
    {
        if (menuPhoto is { } photo && Window.GetWindow(this) is MainWindow window)
            window.AddToAlbum(photo);
    }

    private void EditTags(object sender, RoutedEventArgs e)
    {
        if (menuPhoto is { } photo && Window.GetWindow(this) is MainWindow window)
            window.EditTags(photo);
    }
    private void CopyPhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("CopyPhoto");
        try
        {
            RunAction(PhotoAction.Copy);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
    private void SendPhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SendPhoto");
        try
        {
            RunAction(PhotoAction.Send);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
    private void DeletePhoto(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("DeletePhoto");
        try
        {
            RunAction(PhotoAction.Delete);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void OpenPhotoFolder(object sender, RoutedEventArgs e)
    {
        using var trace = CodeTrace.Enter();
        if (menuPhoto is { } photo && Window.GetWindow(this) is MainWindow window)
            window.OpenPhotoFolder(photo);
    }

    private void RunAction(PhotoAction action)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("RunAction");
        try
        {
            if (menuPhoto is { } photo && Window.GetWindow(this) is MainWindow window)
                window.RunPhotoAction(photo, action);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private void TileLoaded(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("TileLoaded");
        try
        {
            LoadPhoto();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
    private void TileUnloaded(object sender, RoutedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("TileUnloaded");
        try
        {
            loading?.Cancel();
            Thumbnail.Source = null;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
    private void PhotoChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("PhotoChanged");
        try
        {
            if (IsLoaded) LoadPhoto();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private async void LoadPhoto()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("LoadPhoto");
        try
        {
            loading?.Cancel();
            Thumbnail.Source = null;
            Visibility = DataContext is Photo ? Visibility.Visible : Visibility.Hidden;
            VideoBadge.Visibility = Visibility.Collapsed;
            IsGallerySelected = false;
            if (DataContext is not Photo photo || Window.GetWindow(this) is not MainWindow window) return;
            window.SyncGalleryTile(this, photo);
            Thumbnail.LayoutTransform = MainWindow.RotationTransform(window.ManualRotation(photo.Path));

            Placeholder.Visibility = Visibility.Visible;
            VideoBadge.Visibility = photo.IsVideo ? Visibility.Visible : Visibility.Collapsed;
            if (photo.Thumbnail is not { } key)
            {
                Placeholder.Text = photo.IsVideo && photo.Error is null ? "Video" : "Preview unavailable";
                ToolTip = photo.Error is null ? photo.Path : $"{photo.Path}\n{photo.Error}";
                return;
            }

            Placeholder.Text = "Loading…";
            ToolTip = photo.Path;
            using var source = new CancellationTokenSource();
            loading = source;
            try
            {
                await DecodeSlots.WaitAsync(source.Token);
                try
                {
                    var image = await Task.Run(() => window.LoadThumbnail(key), source.Token);
                    if (!source.IsCancellationRequested)
                    {
                        Thumbnail.Source = image;
                        Placeholder.Visibility = Visibility.Collapsed;
                        window.ThumbnailReady();
                    }
                }
                finally { DecodeSlots.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (PhotoImaging.IsImageError(error) || error is Microsoft.Data.Sqlite.SqliteException)
            {
                if (!source.IsCancellationRequested)
                {
                    Placeholder.Text = "Preview unavailable";
                    ToolTip = $"{photo.Path}\n{error.Message}";
                }
            }
            finally
            {
                if (ReferenceEquals(loading, source)) loading = null;
            }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
}
