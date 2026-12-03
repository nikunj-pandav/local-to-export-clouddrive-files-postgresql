namespace AutoDBBackupToGDrive.Model
{
    public static class Utils
    {
        private static List<FileLoggerModel> DataToWrite = new List<FileLoggerModel>();
        public static bool SaveInProgress = false;
        public class FileLoggerModel
        {
            public Guid Id { get; set; } = Guid.NewGuid();
            public string ParentFolderName { get; set; } = "";
            public string FolderFormat { get; set; } = DateTime.UtcNow.ToString(FileLoggerSettings.FolderFormat);
            public string FileFormat { get; set; } = DateTime.UtcNow.ToString(FileLoggerSettings.FileFormat);
            public string Data { get; set; } = "";
            public string AbsoluteFilePath
            {
                get
                {
                    string basePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileLoggerSettings.FolderName, ParentFolderName);
                    if (IsDateWiseFolder)
                    {
                        basePath = Path.Combine(basePath, FolderFormat);
                    }
                    if (!Directory.Exists(basePath))
                    {
                        Directory.CreateDirectory(basePath);
                    }
                    string fileName = IsDateWiseFolder ? FileFormat : FolderFormat;
                    return Path.Combine(basePath, $"{fileName}.txt");
                }
            }
            public bool IsDateWiseFolder { get; internal set; }
        }

        public static void WriteLog(string parentFolderName, string data, bool isDateWiseFolder = true)
        {
            DataToWrite.Add(new FileLoggerModel()
            {
                ParentFolderName = parentFolderName,
                Data = data,
                IsDateWiseFolder = isDateWiseFolder,
            });
        }

        public static void SaveQueuedDataIntoFile()
        {
            SaveInProgress = true;
            try
            {
                var removeList = DataToWrite.Select(x => new FileLoggerModel()
                {
                    Id = x.Id,
                    ParentFolderName = x.ParentFolderName,
                    FolderFormat = x.FolderFormat,
                    FileFormat = x.FileFormat,
                    Data = x.Data,
                    IsDateWiseFolder = x.IsDateWiseFolder,
                }).ToList();
                foreach (FileLoggerModel item in removeList)
                {
                    File.AppendAllText(item.AbsoluteFilePath, Environment.NewLine + item.Data + Environment.NewLine);
                }
                DataToWrite.RemoveAll(x => removeList.Select(y => y.Id).Contains(x.Id));
            }
            catch (Exception ex)
            {
                string errorLogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileLoggerSettings.FolderName, "LoggerError.txt");
                File.AppendAllText(errorLogPath, ex.ToString() + Environment.NewLine);
            }
            finally
            {
                SaveInProgress = false;
            }
        }
    }
}
