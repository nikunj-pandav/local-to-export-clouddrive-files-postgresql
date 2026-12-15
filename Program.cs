using AutoDBBackupToGDrive;
using AutoDBBackupToGDrive.Model;
using Microsoft.Extensions.Configuration;

IHost host = Host.CreateDefaultBuilder(args)
    // Pin content root to the published app folder. Under systemd, process cwd is often "/"
    // which makes config FileSystemWatcher recurse the filesystem → stack overflow → core-dump.
    .UseContentRoot(AppContext.BaseDirectory)
    .ConfigureAppConfiguration((_, config) =>
    {
        foreach (var source in config.Sources.OfType<FileConfigurationSource>())
        {
            source.ReloadOnChange = false;
        }
    })
    .UseWindowsService()
    .UseSystemd()
    .ConfigureServices((hostBuilder, services) =>
    {
        Settings.ConnectionStrings = hostBuilder.Configuration.GetSection("ConnectionStrings").Get<Dictionary<string, string>>() ?? new Dictionary<string, string>();
        Settings.BkpIntervalInMinute = Convert.ToInt32(hostBuilder.Configuration.GetSection("BkpIntervalInMinute")?.Value ?? "480");
        Settings.DriveFolderName = hostBuilder.Configuration.GetSection("DriveFolderName")?.Value ?? "Auto-Backup";

        FileLoggerSettings.FolderName = hostBuilder.Configuration.GetSection("FileLogger:FolderName").Value;
        FileLoggerSettings.FolderFormat = hostBuilder.Configuration.GetSection("FileLogger:FolderFormat").Value;
        FileLoggerSettings.FileFormat = hostBuilder.Configuration.GetSection("FileLogger:FileFormat").Value;
        FileLoggerSettings.TimeSpan = Convert.ToInt32(hostBuilder.Configuration.GetSection("FileLogger:TimeSpan")?.Value ?? "60000");

        services.AddHostedService<Worker>();
    })
    .Build();

await host.RunAsync();
