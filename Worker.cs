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
            Utils.WriteLog("",
                        $"*******************************************************************" + Environment.NewLine
                         + "Service Stopped at : " + DateTimeOffset.UtcNow + Environment.NewLine);
            // Flush once — do not start the logger loop here. A canceled Delay used to throw
            // unhandled TaskCanceledException during shutdown → SIGABRT / systemd core-dump.
            FlushFileLogger();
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
                    DriveService? gDriveService = null;
                    try
                    {
                        gDriveService = createGoogleDriveService();
                    }
                    catch (Exception ex)
                    {
                        Utils.WriteLog("", $"*******************************************************************{Environment.NewLine}" +
                            $"Google Drive credential/init failed at: {DateTimeOffset.UtcNow}{Environment.NewLine}" +
                            System.Text.Json.JsonSerializer.Serialize(new { ex.Message, InnerExceptionMessage = ex.InnerException?.Message, ex.StackTrace }));
                    }

                    tasks.Add(StartPostgresBackup(gDriveService, stoppingToken));
                    await Task.WhenAll(tasks);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Utils.WriteLog($"", $"*******************************************************************" + Environment.NewLine +
                                         "Exception at: " + DateTimeOffset.UtcNow + " \nException: " + System.Text.Json.JsonSerializer.Serialize(new { ex.Message, InnerExceptionMessage = ex.InnerException?.Message, ex.StackTrace, ex.Source, ex.HelpLink }));
                    FlushFileLogger();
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

                            string pgDumpPath = ResolvePgDumpPath();
                            // Do not quote paths here — no shell is used, quotes become part of the path.
                            string arguments = $"-Fp -h {builder.Host} -p {builder.Port} -U {builder.Username} -f {FilePath} {dbName}";

                            using var process = new Process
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

                            process.StartInfo.Environment["PGPASSWORD"] = builder.Password;

                            process.Start();
                            // Read both streams while the process runs to avoid pipe-buffer deadlock.
                            var stdoutTask = process.StandardOutput.ReadToEndAsync(stoppingToken);
                            var stderrTask = process.StandardError.ReadToEndAsync(stoppingToken);
                            await process.WaitForExitAsync(stoppingToken);
                            string stdout = await stdoutTask;
                            string stderr = await stderrTask;

                            if (process.ExitCode != 0)
                            {
                                throw new Exception($"pg_dump failed (exit {process.ExitCode}): {stderr}");
                            }

                            if (File.Exists(FilePath))
                            {
                                using (FileStream fs = new FileStream(zipFilePath, FileMode.Create))
                                using (ZipArchive arch = new ZipArchive(fs, ZipArchiveMode.Create))
                                {
                                    arch.CreateEntryFromFile(FilePath, FileName);
                                }

                                try { File.Delete(FilePath); } catch { /* best effort */ }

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
                                    $"Dump file not found for DB: {dbName}" +
                                    (string.IsNullOrWhiteSpace(stdout) ? "" : Environment.NewLine + stdout));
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

        private async Task<string?> AddUpdateFiles(DriveService? driveService, string filePath, string gDriveFileName)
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

        private static string ResolvePgDumpPath()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                const string windowsPath = "C:/Program Files/PostgreSQL/17/bin/pg_dump.exe";
                if (File.Exists(windowsPath))
                {
                    return windowsPath;
                }

                return "pg_dump.exe";
            }

            string[] linuxCandidates =
            {
                "/usr/bin/pg_dump",
                "/usr/local/bin/pg_dump",
                "/bin/pg_dump"
            };

            foreach (string candidate in linuxCandidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            // Fall back to PATH (requires postgresql-client installed).
            return "pg_dump";
        }

        private void SetLinuxDirectoryPermissions(string directoryPath)
        {
            try
            {
                var processStartInfo = new ProcessStartInfo
                {
                    FileName = "/bin/chmod",
                    // No shell: do not wrap the path in quotes.
                    ArgumentList = { "777", directoryPath },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var process = Process.Start(processStartInfo);
                if (process != null)
                {
                    if (!process.WaitForExit(5000))
                    {
                        try { process.Kill(entireProcessTree: true); } catch { }
                        Utils.WriteLog("", "Failed to set directory permissions: chmod timed out");
                        return;
                    }

                    if (process.ExitCode != 0)
                    {
                        string error = process.StandardError.ReadToEnd();
                        Utils.WriteLog("", $"Failed to set directory permissions: {error}");
                    }
                }
            }
            catch (Exception ex)
            {
                Utils.WriteLog("", $"Warning: Could not set directory permissions automatically: {ex.Message}. " +
                    "Ensure the service user can write to " + directoryPath);
            }
        }

        #region FileLogger
        private static void FlushFileLogger()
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
                // best effort during shutdown / error paths
            }
        }

        private async Task StartFileLogger(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    FlushFileLogger();
                    await Task.Delay(FileLoggerSettings.TimeSpan, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    // keep logger alive
                }
            }

            FlushFileLogger();
        }
        #endregion
    }
}