using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.ReactiveUI;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Formatting.Compact;
using System;
using System.IO;

namespace Singularity
{
    class Program
    {
        // Initialization code. Don't use any Avalonia or WPF types until Get
        // Instance() is called.
        [STAThread]
        public static void Main(string[] args)
        {
            // IPv4 only. .NET tries a site's IPv6 address first and, on a network that hands out IPv6 addresses but
            // doesn't route them, waits the full 21 s connect timeout before trying IPv4: every Spotify link, chart
            // lookup and download took 21 s longer. Nothing here needs IPv6 (Soulseek and the phone server are IPv4).
            AppContext.SetSwitch("System.Net.DisableIPv6", true);

            Singularity.Configuration.RuntimeOptions.Initialize(args);

            // Build configuration for Serilog
            var configuration = new ConfigurationBuilder()
                // Next to the program: a shortcut or script can start it from any folder.
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Production"}.json", optional: true)
                .Build();

            // Determine a deterministic log directory
            var currentDirectory = Directory.GetCurrentDirectory();
            var csprojInCurrentDir = File.Exists(Path.Combine(currentDirectory, "Singularity.csproj"));
            // A development run: the source folder is the current directory and this build runs from inside it
            // (bin\...). An installed copy merely started from the source folder logs where installed copies do.
            var runsFromSource = csprojInCurrentDir && AppContext.BaseDirectory.StartsWith(
                Path.GetFullPath(currentDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            var isDevelopment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") == "Development" || runsFromSource;

            var logDirectory = isDevelopment
                ? Path.Combine(currentDirectory, "logs")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Singularity", "logs");

            // Ensure log directory exists
            Directory.CreateDirectory(logDirectory);

            // Create a unique log file per app run
            var runId = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            var runJsonLogPath = Path.Combine(logDirectory, $"run_{runId}.json");
            var runTxtLogPath = Path.Combine(logDirectory, $"run_{runId}.txt");

            AppContext.SetData("Singularity.LogDirectory", logDirectory);
            AppContext.SetData("Singularity.RunJsonLogPath", runJsonLogPath);
            AppContext.SetData("Singularity.RunTxtLogPath", runTxtLogPath);

            // Initialize Serilog with proper log paths
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .ReadFrom.Configuration(configuration)
                .WriteTo.File(
                    path: runJsonLogPath,
                    formatter: new CompactJsonFormatter(),
                    rollingInterval: RollingInterval.Infinite,
                    retainedFileCountLimit: 7)
                .WriteTo.File(
                    path: runTxtLogPath,
                    outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}",
                    rollingInterval: RollingInterval.Infinite,
                    retainedFileCountLimit: 7)
                .WriteTo.Logger(l => l
                    .Filter.ByIncludingOnly(e => e.Properties.ContainsKey("SourceContext") && e.Properties["SourceContext"].ToString().Contains("DownloadManager"))
                    .WriteTo.File(Path.Combine(logDirectory, "downloads.log"), rollingInterval: RollingInterval.Day, outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"))
                 .WriteTo.Logger(l => l
                    .Filter.ByIncludingOnly(e => e.Properties.ContainsKey("SourceContext") && e.Properties["SourceContext"].ToString().Contains("BuildService"))
                    .WriteTo.File(Path.Combine(logDirectory, "build_runs.log"), rollingInterval: RollingInterval.Day))
                .CreateLogger();

            try
            {
                Log.Information("Starting Singularity application | RunJsonLog: {RunJsonLogPath} | RunTxtLog: {RunTxtLogPath}", runJsonLogPath, runTxtLogPath);
                if (Singularity.Configuration.RuntimeOptions.Offline)
                    Log.Warning("Offline mode: Soulseek connections and startup network checks are disabled");
                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Application terminated unexpectedly");
                throw;
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }

        // Avalonia configuration, don't remove; also used by visual designer.
        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .LogToTrace()
                .UseReactiveUI();
    }
}
