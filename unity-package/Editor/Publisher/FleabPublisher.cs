using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor.Build.Reporting;

namespace Fleab.Publisher
{
    /// <summary>Call on Unity's Editor thread. Await the final archive path.</summary>
    public static class FleabPublisher
    {
        /// <summary>Publish a successful standalone player regardless of automatic settings.</summary>
        public static Task<string> PublishBuildAsync(BuildReport report,
            IProgress<(string phase, float fraction)> progress = null, CancellationToken cancellationToken = default)
            => PublisherController.Request(() =>
                SuccessfulBuildHook.Capture(report, explicitRequest: true)
                ?? throw new ArgumentException("Expected a successful desktop player build.", nameof(report)),
                progress, cancellationToken);

        /// <summary>Publish the contents of a folder. Executables use archive-relative paths.</summary>
        public static Task<string> PublishFolderAsync(string outputPath, string productName, string version,
            string platform, bool server = false, string[] executableFiles = null,
            IProgress<(string phase, float fraction)> progress = null, CancellationToken cancellationToken = default)
            => PublisherController.Request(() =>
            {
                if (string.IsNullOrWhiteSpace(outputPath) || string.IsNullOrWhiteSpace(productName) ||
                    string.IsNullOrWhiteSpace(version))
                    throw new ArgumentException("Supply a folder, product name and version.");
                if (platform is not ("Windows64" or "WindowsARM64" or "Linux64" or "LinuxARM64"
                    or "macOS" or "macOS64" or "macOSARM64"))
                    throw new ArgumentException("Unknown Fleab platform.", nameof(platform));

                var folder = new DirectoryInfo(outputPath);
                if (folder.Parent == null || !folder.Exists || UnixMetadata.Link(folder.FullName) != null)
                    throw new IOException("Choose an existing, regular output folder: " + outputPath);
                string[] entries = folder.GetFileSystemInfos().Select(item => item.Name)
                    .OrderBy(name => name, StringComparer.Ordinal).ToArray();
                if (entries.Length == 0) throw new IOException("The output folder is empty.");
                return new BuildRecord
                {
                    root = folder.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    entries = entries, product = productName, version = version, platform = platform, server = server,
                    timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
                    executableFiles = executableFiles?.ToArray()
                };
            }, progress, cancellationToken);

        /// <summary>Repeat the last explicit request using the current publishing destination.</summary>
        public static Task<string> RetryAsync(IProgress<(string phase, float fraction)> progress = null,
            CancellationToken cancellationToken = default)
            => PublisherController.Request(PublisherController.ExplicitRecord, progress, cancellationToken);
    }
}
