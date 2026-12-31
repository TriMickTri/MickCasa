using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using MickCasa.Indexing;

namespace MickCasa.App;

public partial class MainWindow
{
    private MediaElement? video;
    private bool videoPlaying;
    private DispatcherTimer? videoClock;
    private bool draggingVideoSeek;
    private bool updatingVideoSeek;
    private string? videoPath;
    private int videoMetadataRotation;

    private void OpenVideo(string path)
    {
        // A new player prevents late events from updating a different clip.
        var player = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            Stretch = Stretch.Uniform
        };
        player.MediaOpened += async (_, _) =>
        {
            if (video != player) return;
            VideoSeekBar.Maximum = player.NaturalDuration.HasTimeSpan
                ? player.NaturalDuration.TimeSpan.TotalSeconds : 0;
            VideoSeekBar.IsEnabled = VideoSeekBar.Maximum > 0;
            RefreshVideoSeek();
            videoClock ??= new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background,
                (_, _) => RefreshVideoSeek(), Dispatcher);
            videoClock.Start();
            ViewerStatus.Text = "";
            if (viewerIndex >= 0 && viewerIndex < viewerPhotos.Length)
                _ = RefreshViewerFileDetails(viewerPhotos[viewerIndex]);
            VideoControls.Visibility = Visibility.Visible;
            var orientation = await Task.Run(() => VideoOrientation.Read(path));
            if (video != player) return;
            videoMetadataRotation = orientation.CorrectionFor(player.NaturalVideoWidth, player.NaturalVideoHeight);
            UpdateVideoRotation();
        };
        player.MediaEnded += (_, _) =>
        {
            if (video != player) return;
            player.Stop();
            SetVideoPlaying(false);
        };
        player.MediaFailed += (_, args) =>
        {
            if (video != player) return;
            CloseVideo();
            ViewerStatus.Text = $"{path}\nCould not play this video. {args.ErrorException.Message}";
        };

        ViewerStatus.Text = "Opening video…";
        video = player;
        videoPath = path;
        videoMetadataRotation = 0;
        UpdateVideoRotation();
        ViewerContent.Children.Add(player);
        player.Source = new Uri(path, UriKind.Absolute);
        player.Play();
        SetVideoPlaying(true);
    }

    private void UpdateVideoRotation()
    {
        if (video is { } player && videoPath is { } path)
            player.LayoutTransform = RotationTransform(videoMetadataRotation + ManualRotation(path));
    }

    private void RefreshVideoSeek()
    {
        if (video is not { } player || draggingVideoSeek) return;
        updatingVideoSeek = true;
        try { VideoSeekBar.Value = player.Position.TotalSeconds; }
        finally { updatingVideoSeek = false; }
        UpdateVideoTime(player.Position);
    }

    private void BeginVideoSeek(object sender, DragStartedEventArgs e) => draggingVideoSeek = true;

    private void EndVideoSeek(object sender, DragCompletedEventArgs e)
    {
        draggingVideoSeek = false;
        if (e.Canceled) RefreshVideoSeek();
        else VideoSeekChanged();
    }

    private void VideoSeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => VideoSeekChanged();

    private void VideoSeekChanged()
    {
        if (updatingVideoSeek || video is not { } player || !VideoSeekBar.IsEnabled) return;
        var position = TimeSpan.FromSeconds(VideoSeekBar.Value);
        if (!draggingVideoSeek) player.Position = position;
        UpdateVideoTime(position);
    }

    private void UpdateVideoTime(TimeSpan position)
    {
        string elapsed = FormatVideoTime(position);
        VideoTime.Text = VideoSeekBar.IsEnabled
            ? $"{elapsed} / {FormatVideoTime(TimeSpan.FromSeconds(VideoSeekBar.Maximum))}" : elapsed;
    }

    private static string FormatVideoTime(TimeSpan time) => time.TotalHours >= 1
        ? $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}"
        : $"{time.Minutes}:{time.Seconds:D2}";

    private void ToggleVideoPlayback(object sender, RoutedEventArgs e)
    {
        if (video is not { } player) return;
        if (videoPlaying) player.Pause();
        else player.Play();
        SetVideoPlaying(!videoPlaying);
    }

    private void RestartVideo(object sender, RoutedEventArgs e)
    {
        if (video is not { } player) return;
        player.Stop();
        player.Play();
        SetVideoPlaying(true);
    }

    private void SetVideoPlaying(bool playing)
    {
        videoPlaying = playing;
        PlayVideoButton.Content = playing ? "Pause" : "Play";
    }

    private void CloseVideo()
    {
        if (video is not { } player) return;
        video = null;
        videoClock?.Stop();
        draggingVideoSeek = false;
        VideoSeekBar.IsEnabled = false;
        VideoSeekBar.Value = 0;
        player.Close();
        ViewerContent.Children.Remove(player);
        VideoControls.Visibility = Visibility.Collapsed;
    }
}
