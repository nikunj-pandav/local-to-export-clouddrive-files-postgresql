using Google.Apis.Auth.OAuth2;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Upload;
using Google.Apis.Util.Store;

namespace AutoDBBackupToGDrive.Model
{
    public static class AutoDBBackupToGDriveHelper
    {
        private static string PathToServiceAccountKeyFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "ServiceAccountCred.json");

        public static GoogleCredential GetCredentials()
        {
            GoogleCredential credential;

            credential = GoogleCredential.FromFile(PathToServiceAccountKeyFile)
                .CreateScoped(new string[] {
                    DriveService.ScopeConstants.Drive
                });
            return credential;
        }

        public static DriveService GetDriveService(GoogleCredential credential)
        {
            DriveService service = new DriveService(new BaseClientService.Initializer()
            {
                HttpClientInitializer = credential,
                ApplicationName = "FileBackup"
            });
            return service;
        }

        public static bool IsFolderExist(this DriveService service, string folderName)
        {
            List<Google.Apis.Drive.v3.Data.File> files = new List<Google.Apis.Drive.v3.Data.File>();
            Google.Apis.Drive.v3.Data.FileList? results = null;
            do
            {
                var request = service.Files.List();
                request.PageSize = 1000;
                request.PageToken = results?.NextPageToken;
                request.Q = "mimeType in 'application/vnd.google-apps.folder' and trashed = false";
                results = request.Execute();
                if (results != null && results.Files != null)
                {
                    files.AddRange(results.Files);
                }
            } while (results?.NextPageToken != null);
            return files.Any(x => x?.Name?.ToLower() == folderName.ToLower());
        }

        public static string? GetFolderId(this DriveService service, string folderName)
        {
            List<Google.Apis.Drive.v3.Data.File> files = new List<Google.Apis.Drive.v3.Data.File>();
            Google.Apis.Drive.v3.Data.FileList? results = null;
            do
            {
                var request = service.Files.List();
                request.PageSize = 1000;
                request.PageToken = results?.NextPageToken;
                request.Q = "mimeType in 'application/vnd.google-apps.folder' and trashed = false";
                results = request.Execute();
                if (results != null && results.Files != null)
                {
                    files.AddRange(results.Files);
                }
            } while (results?.NextPageToken != null);
            return files.FirstOrDefault(x => x?.Name?.ToLower() == folderName.ToLower())?.Id;
        }

        public static Google.Apis.Drive.v3.Data.File? GetFileByFolderId(this DriveService service, string filename, string folderId)
        {
            List<Google.Apis.Drive.v3.Data.File> files = new List<Google.Apis.Drive.v3.Data.File>();
            Google.Apis.Drive.v3.Data.FileList? results = null;
            do
            {
                var request = service.Files.List();
                request.PageSize = 1000;
                request.PageToken = results?.NextPageToken;
                request.Q = "parents in '" + folderId + "' and trashed = false";
                results = request.Execute();
                if (results != null && results.Files != null)
                {
                    files.AddRange(results.Files);
                }
            } while (results?.NextPageToken != null);
            return files.FirstOrDefault(x => x?.Name?.ToLower() == filename.ToLower());
        }

        public static string? CreateFolder(this DriveService service, string folderName)
        {
            Google.Apis.Drive.v3.Data.File body = new Google.Apis.Drive.v3.Data.File();
            body.Name = folderName;
            body.MimeType = "application/vnd.google-apps.folder";

            Google.Apis.Drive.v3.Data.File folder = service.Files.Create(body).Execute();
            return folder?.Id;
        }

        public static async Task<string?> AddFile(this DriveService service, string fileNameForGdrive, string filePath, string? pathToDriveFolderId = "")
        {
            var fileMetadata = new Google.Apis.Drive.v3.Data.File()
            {
                Name = fileNameForGdrive,
                Parents = pathToDriveFolderId?.Split("/")
            };

            await using (var fsSource = new FileStream(filePath, FileMode.Open, FileAccess.Read))
            {
                var request = service.Files.Create(fileMetadata, fsSource, "application/x-zip-compressed");
                request.Fields = "*";
                var results = await request.UploadAsync(CancellationToken.None);

                if (results.Status == UploadStatus.Failed)
                {
                    Console.WriteLine($"Error uploading file: {results.Exception.Message}");
                }
                return request.ResponseBody?.Id;
            }
        }

        public static async Task<string?> UpdateFile(this DriveService service, string fileIdForUpdate, string fileNameForGdrive, string filePath, string? pathToDriveFolderId = "")
        {
            var fileMetadata = new Google.Apis.Drive.v3.Data.File()
            {
                Name = fileNameForGdrive
            };

            await using (var uploadStream = new FileStream(filePath, FileMode.Open, FileAccess.Read))
            {
                var updateRequest = service.Files.Update(fileMetadata, fileIdForUpdate, uploadStream, "application/x-zip-compressed");
                foreach (string path in (pathToDriveFolderId?.Split("/") ?? new string[] { }))
                {
                    updateRequest.AddParents = path;
                }
                var result = await updateRequest.UploadAsync(CancellationToken.None);

                if (result.Status == UploadStatus.Failed)
                {
                    Console.WriteLine($"Error uploading file: {result.Exception.Message}");
                }
                return updateRequest.ResponseBody?.Id;
            }
        }
    }
}
