using System.Windows;

using MickCasa.Catalog;

namespace MickCasa.App;

public partial class App : Application
{
    internal static string ReleaseIdentifier { get; } = typeof(App).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
        .Single().InformationalVersion;

    private Mutex? instance;
    private bool ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(global::MickCasa.App.MainWindow.CatalogDirectory.ToUpperInvariant())));
        instance = new Mutex(false, $@"Local\MickCasa.{name}");
        try { ownsMutex = instance.WaitOne(0); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (!ownsMutex)
        {
            MessageBox.Show("MickCasa is already open.", "MickCasa");
            Shutdown();
            return;
        }
        string dataDirectory = global::MickCasa.App.MainWindow.CatalogDirectory;
        CodeTrace.Configure(dataDirectory, CodeTrace.ReadSetting(dataDirectory));
        using var trace = CodeTrace.Enter();
        try { base.OnStartup(e); }
        catch (Exception error)
        {
            trace?.Fail(error);
            throw;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("OnExit");
        try
        {
            if (ownsMutex) instance?.ReleaseMutex();
            instance?.Dispose();
            base.OnExit(e);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
}
