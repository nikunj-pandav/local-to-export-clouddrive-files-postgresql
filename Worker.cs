using AutoDBBackupToGDrive.Model;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Drive.v3;
using Npgsql;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace AutoDBBackupToGDrive
{
    public class Worker : BackgroundService
    {
        public Worker() { }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            Utils.WriteLog($"",
                        $"*******************************************************************" + Environment.NewLine
                         + "Service Stopped at : " + DateTimeOffset.UtcNow + Environment.NewLine);
            await StartFileLogger(new CancellationTokenSource(TimeSpan.FromSeconds(1)).Token);
            await base.StopAsync(cancellationToken);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    Utils.WriteLog($"",
                        $"*******************************************************************" + Environment.NewLine +
                         "Service Started at : " + DateTimeOffset.UtcNow + Environment.NewLine);
                    List<Task> tasks = new List<Task>();
                    tasks.Add(StartFileLogger(stoppingToken));
                    DriveService? gDriveService = createGoogleDriveService();
                    tasks.Add(StartPostgresBackup(gDriveService, stoppingToken));
                    await Task.WhenAll(tasks);
                }
                catch (Exception ex)
                {
                    Utils.WriteLog($"", $"*******************************************************************" + Environment.NewLine +
                                         "Exception at: " + DateTimeOffset.UtcNow + " \nException: " + System.Text.Json.JsonSerializer.Serialize(new { ex.Message, InnerExceptionMessage = ex.InnerException?.Message, ex.StackTrace, ex.Source, ex.HelpLink }));
                    await StartFileLogger(new CancellationTokenSource(TimeSpan.FromSeconds(1)).Token);
                }
                finally
                {
                    await Task.Delay(5000, stoppingToken);
                }
            }
        }

        private async Task<DriveService?> StartPostgresBackup(DriveService? gDriveService, CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (gDriveService == null)
                    {
                        gDriveService = createGoogleDriveService();
                    }

                    string backupDIR = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PGBackup");
                    if (!Directory.Exists(backupDIR))
                    {
                        Directory.CreateDirectory(backupDIR);

                        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                        {
                            SetLinuxDirectoryPermissions(backupDIR);
                        }
                    }

                    foreach (var connectionString in Settings.ConnectionStrings.Values)
                    {
                        try
                        {
                            var builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
                            string dbName = builder.Database;

                            // Backup paths
                            string FileName = $"{dbName}.sql";
                            string FilePath = Path.Combine(backupDIR, FileName);
                            string zipFileName = $"{dbName}.zip";
                            string zipFilePath = Path.Combine(backupDIR, zipFileName);

                            // Cleanup old files
                            if (File.Exists(FilePath)) File.Delete(FilePath);
                            if (File.Exists(zipFilePath)) File.Delete(zipFilePath);

                            // pg_dump path
                            string pgDumpPath = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                                ? "C:/Program Files/PostgreSQL/17/bin/pg_dump.exe"
                                : "/usr/bin/pg_dump";

                            // pg_dump arguments for plain SQL
                            string arguments = $"-Fp -h {builder.Host} -p {builder.Port} -U {builder.Username} -f \"{FilePath}\" {dbName}";

                            var process = new Process
                            {
                                StartInfo = new ProcessStartInfo
                                {
                                    FileName = pgDumpPath,
                                    Arguments = arguments,
                                    RedirectStandardError = true,
                                    RedirectStandardOutput = true,
                                    UseShellExecute = false,
                                    CreateNoWindow = true
                                }
                            };

                            // Set password for pg_dump
                            process.StartInfo.Environment["PGPASSWORD"] = builder.Password;

                            // Start dump process
                            process.Start();
                            await process.WaitForExitAsync(stoppingToken);

                            if (process.ExitCode != 0)
                            {
                                string error = await process.StandardError.ReadToEndAsync();
                                throw new Exception($"pg_dump failed: {error}");
                            }

                            // Check if dump file exists and zip it
                            if (File.Exists(FilePath))
                            {
                                using (FileStream fs = new FileStream(zipFilePath, FileMode.Create))
                                using (ZipArchive arch = new ZipArchive(fs, ZipArchiveMode.Create))
                                {
                                    arch.CreateEntryFromFile(FilePath, FileName);
                                }

                                // Upload zip to Google Drive
                                await AddUpdateFiles(gDriveService, zipFilePath, zipFileName);

                                Utils.WriteLog("",
                                    "*******************************************************************" + Environment.NewLine +
                                    $"Postgres DB Backup Success: {zipFileName}" + Environment.NewLine +
                                    $"Backup Time (UTC): {DateTimeOffset.UtcNow}");
                            }
                            else
                            {
                                Utils.WriteLog("",
                                    "*******************************************************************" + Environment.NewLine +
                                    $"Dump file not found for DB: {dbName}");
                            }
                        }
                        catch (Exception ex)
                        {
                            Utils.WriteLog("",
                                "*******************************************************************" + Environment.NewLine +
                                "Exception at: " + DateTimeOffset.UtcNow + Environment.NewLine +
                                System.Text.Json.JsonSerializer.Serialize(new
                                {
                                    ex.Message,
                                    InnerExceptionMessage = ex.InnerException?.Message,
                                    ex.StackTrace,
                                    ex.Source
                                }));
                        }
                    }

                }
                catch (Exception ex)
                {
                    Utils.WriteLog("",
                        "*******************************************************************" + Environment.NewLine +
                        "Fatal Exception at: " + DateTimeOffset.UtcNow + Environment.NewLine +
                        System.Text.Json.JsonSerializer.Serialize(new
                        {
                            ex.Message,
                            InnerExceptionMessage = ex.InnerException?.Message,
                            ex.StackTrace
                        }));
                }
                finally
                {
                    Utils.WriteLog("",
                        "*******************************************************************" + Environment.NewLine +
                        "Postgres Worker running at: " + DateTimeOffset.UtcNow);

                    await Task.Delay(
                        TimeSpan.FromMinutes(Settings.BkpIntervalInMinute),
                        stoppingToken);
                }
            }

            return gDriveService;
        }


        private DriveService? createGoogleDriveService()
        {
            GoogleCredential credential = AutoDBBackupToGDriveHelper.GetCredentials();
            if (credential != null)
            {
                DriveService driveService = AutoDBBackupToGDriveHelper.GetDriveService(credential);
                return driveService;
            }
            return null;
        }

        private async Task<string?> AddUpdateFiles(DriveService driveService, string filePath, string gDriveFileName)
        {
            string? fileId = null;
            if (driveService != null)
            {
                string? folderId = driveService.GetFolderId(Settings.DriveFolderName);
                if (string.IsNullOrWhiteSpace(folderId))
                {
                    folderId = driveService.CreateFolder(Settings.DriveFolderName);
                }
                if (!string.IsNullOrWhiteSpace(folderId))
                {
                    Google.Apis.Drive.v3.Data.File? file = driveService.GetFileByFolderId(gDriveFileName, (folderId ?? ""));
                    if (file != null)
                    {
                        fileId = await driveService.UpdateFile(file.Id, gDriveFileName, filePath, folderId);
                    }
                    else
                    {
                        fileId = await driveService.AddFile(gDriveFileName, filePath, folderId);
                    }
                }
            }
            return fileId;
        }

        private void SetLinuxDirectoryPermissions(string directoryPath)
        {
            try
            {
                // Set permissions to 777 (rwxrwxrwx) so SQL Server (mssql user) can write
                // Alternatively, you can use 775 if you want more restrictive permissions
                var processStartInfo = new ProcessStartInfo
                {
                    FileName = "/bin/chmod",
                    Arguments = $"777 \"{directoryPath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(processStartInfo))
                {
                    if (process != null)
                    {
                        process.WaitForExit(5000); // Wait up to 5 seconds
                        if (process.ExitCode != 0)
                        {
                            string error = process.StandardError.ReadToEnd();
                            Utils.WriteLog("", $"Failed to set directory permissions: {error}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Log but don't fail - permissions might be set manually
                Utils.WriteLog("", $"Warning: Could not set directory permissions automatically: {ex.Message}. " +
                    "Please ensure the directory is writable by the mssql user (e.g., run: chmod 777 " + directoryPath + " or chown mssql:mssql " + directoryPath + ")");
            }
        }

        #region FileLogger
        private async Task StartFileLogger(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {

                    if (!Utils.SaveInProgress)
                    {
                        Utils.SaveQueuedDataIntoFile();
                    }
                }
                catch
                {

                }
                finally
                {
                    await Task.Delay(FileLoggerSettings.TimeSpan, stoppingToken);
                }
            }
        }
        #endregion
    }
}