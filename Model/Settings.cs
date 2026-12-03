namespace AutoDBBackupToGDrive.Model
{
    public static class Settings
    {
        public static int BkpIntervalInMinute { get; set; }
        public static string DriveFolderName { get; set; }
        public static Dictionary<string, string> ConnectionStrings { get; set; } = new Dictionary<string, string>();
    }

    public static class FileLoggerSettings
    {
        public static string FolderName { get; set; } = "";
        public static string FolderFormat { get; set; } = "";
        public static string FileFormat { get; set; } = "";
        public static int TimeSpan { get; set; }
    }
}