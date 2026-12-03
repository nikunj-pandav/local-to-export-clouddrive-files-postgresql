using AutoDBBackupToGDrive;
using AutoDBBackupToGDrive.Model;

IHost host = Host.CreateDefaultBuilder(args)
    .UseWindowsService() // Linux systemd service support
    .ConfigureServices((hostBuilder, services) =>
    {
        Settings.ConnectionStrings = hostBuilder.Configuration.GetSection("ConnectionStrings").Get<Dictionary<string, string>>() ?? new Dictionary<string, string>();
        Settings.BkpIntervalInMinute = Convert.ToInt32(hostBuilder.Configuration.GetSection("BkpIntervalInMinute")?.Value ?? "480");
        Settings.DriveFolderName = hostBuilder.Configuration.GetSection("DriveFolderName")?.Value ?? "Auto-Backup";

        //File Loger
        FileLoggerSettings.FolderName = hostBuilder.Configuration.GetSection("FileLogger:FolderName").Value;
        FileLoggerSettings.FolderFormat = hostBuilder.Configuration.GetSection("FileLogger:FolderFormat").Value;
        FileLoggerSettings.FileFormat = hostBuilder.Configuration.GetSection("FileLogger:FileFormat").Value;
        FileLoggerSettings.TimeSpan = Convert.ToInt32(hostBuilder.Configuration.GetSection("FileLogger:TimeSpan")?.Value ?? "60000");

        services.AddHostedService<Worker>();
    })
    .Build();

await host.RunAsync();
