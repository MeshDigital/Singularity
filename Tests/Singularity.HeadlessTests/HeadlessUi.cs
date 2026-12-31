using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Singularity.Configuration;
using Singularity.Data;
using Singularity.Services;
using Singularity.Services.Karaoke;
using Singularity.ViewModels.Karaoke;
using Singularity.Views;
using Singularity.Views.Avalonia;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace Singularity.HeadlessTests;

/// <summary>
/// The real app, styles and main window on one headless Avalonia session (as in ORBIT's headless tests): its own UI
/// thread, a throwaway profile and database, no network, and the <see cref="DemoSongs"/> as its karaoke collection.
/// </summary>
public sealed class HeadlessUi
{
    private static readonly BlockingCollection<Action> Queue = new();
    private static readonly Lazy<HeadlessUi> Instance = new(Start);

    public ServiceProvider Services { get; private set; } = null!;
    public MainViewModel Main { get; private set; } = null!;
    public MainWindow Window { get; private set; } = null!;
    public SongSelectViewModel SongSelect => Services.GetRequiredService<SongSelectViewModel>();

    /// <summary>Runs a test on the UI thread.</summary>
    public static void Run(Action<HeadlessUi> test)
    {
        var ui = Instance.Value;
        Exception? failure = null;
        using var done = new ManualResetEventSlim();
        Queue.Add(() =>
        {
            try { test(ui); }
            catch (Exception ex) { failure = ex; }
            finally { done.Set(); }
        });
        if (!done.Wait(TimeSpan.FromSeconds(90))) throw new TimeoutException("The UI thread didn't finish the test in 90 s.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static HeadlessUi Start()
    {
        var ui = new HeadlessUi();
        Exception? failure = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try { ui.Initialize(); }
            catch (Exception ex) { failure = ex; }
            finally { ready.Set(); }
            if (failure is null)
                foreach (var work in Queue.GetConsumingEnumerable()) work();
        }) { IsBackground = true, Name = "Headless UI" };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return ui;
    }

    private void Initialize()
    {
        var root = Path.Combine(Path.GetTempPath(), "singularity-headless", Guid.NewGuid().ToString("N"));
        var songs = Path.Combine(root, "songs");
        Directory.CreateDirectory(songs);
        DemoSongs.Write(songs);
        Environment.SetEnvironmentVariable(SingularityPaths.DbPathEnvironmentVariable, Path.Combine(root, "library.db"));
        Environment.SetEnvironmentVariable(KaraokeLibrary.SongsDirEnvironmentVariable, songs);
        Environment.SetEnvironmentVariable(RuntimeOptions.OfflineEnvironmentVariable, "1");
        RuntimeOptions.Initialize(Array.Empty<string>());
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a temp folder left behind */ }
        };

        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .UseReactiveUI()
            .SetupWithoutStarting();

        var services = new ServiceCollection();
        App.ConfigureSharedServices(services);
        // Settings, queue, scores and stems go to the throwaway folder, never to the profile of whoever runs the tests.
        services.AddSingleton(new ConfigManager(Path.Combine(root, "config.ini")));
        services.AddSingleton(new Singularity.Karaoke.Party.PartyQueue(Path.Combine(root, "party-queue.json")));
        services.AddSingleton(new Singularity.Karaoke.Party.SongRequests(Path.Combine(root, "song-requests.json")));
        services.AddSingleton(sp => new HighScoreStore(sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HighScoreStore>>(), Path.Combine(root, "highscores.json")));
        services.AddSingleton(new StemStore(Path.Combine(root, "stems")));
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<Singularity.Services.Karaoke.Ingest.KaraokeIngestService>(sp, Path.Combine(root, "ingest-pending.json")));
        Services = services.BuildServiceProvider();
        typeof(App).GetProperty(nameof(App.Services))!.SetValue(Application.Current, Services);
        WaitFor(Services.GetRequiredService<DatabaseService>().InitAsync());

        Main = Services.GetRequiredService<MainViewModel>();
        Window = new MainWindow { DataContext = Main, Width = 1440, Height = 900 };
        ToolTip.SetServiceEnabled(Window, false);
        Window.Show();
        Main.IsInitializing = false;
        Main.ConnectionViewModel.IsLoginOverlayVisible = false;
        foreach (var host in Window.GetVisualDescendants().OfType<TransitioningContentControl>()) host.PageTransition = null;
        Settle();
    }

    public void Open(string page)
    {
        Services.GetRequiredService<INavigationService>().NavigateTo(page);
        Main.ConnectionViewModel.IsLoginOverlayVisible = false;
        Settle();
    }

    /// <summary>Opens song select with the demo songs loaded and the first one highlighted.</summary>
    public SongSelectViewModel OpenSongSelect()
    {
        Open("Karaoke");
        Until(() => SongSelect.Songs.Count == DemoSongs.Count, "the demo songs to load");
        return SongSelect;
    }

    /// <summary>Lets bindings, layout, animations and background decoding run for a moment.</summary>
    public void Settle(int ms = 250)
    {
        var watch = Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(10);
        } while (watch.ElapsedMilliseconds < ms);
    }

    public void Until(Func<bool> condition, string what, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"Waited {seconds} s for {what}.");
            Settle(20);
        }
        Settle(50);
    }

    private void WaitFor(Task task)
    {
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Saves a photo of a window when SNAP_DIR is set, for looking at the design; does nothing in an ordinary test run.
    /// </summary>
    public void Photo(string name, TopLevel? of = null)
    {
        if (Environment.GetEnvironmentVariable("SNAP_DIR") is not { Length: > 0 } dir) return;
        Settle(600);
        Directory.CreateDirectory(dir);
        using var frame = (of ?? Window).CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, name + ".png"));
    }
}
