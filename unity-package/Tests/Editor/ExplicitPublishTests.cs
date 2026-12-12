using System;
using System.Collections;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.TestTools;
using ZstdSharp;

namespace Fleab.Publisher.Tests
{
    public sealed class ExplicitPublishTests
    {
        sealed class Callback : IProgress<(string phase, float fraction)>
        {
            public Action<string> OnPhase;
            public void Report((string phase, float fraction) value) => OnPhase(value.phase);
        }

        [UnityTest]
        public IEnumerator FolderFailureCancellationAndRetry()
        {
            string root = Path.Combine(Path.GetTempPath(), "fleab-" + Guid.NewGuid().ToString("N"));
            string source = Path.Combine(root, "source");
            string destination = Path.Combine(root, "published");
            var settings = PublisherSettings.instance;
            string original = EditorJsonUtility.ToJson(settings);
            const string retryPath = "Library/Fleab/last-explicit.json";
            byte[] prior = File.Exists(retryPath) ? File.ReadAllBytes(retryPath) : null;
            try
            {
                Directory.CreateDirectory(Path.Combine(source, "bin"));
                File.WriteAllText(Path.Combine(source, "bin", "player"), "test player");
                File.WriteAllText(Path.Combine(source, "notes.txt"), "notes");
                settings.automaticPublishing = false;
                settings.excludeGameClients = settings.excludeDedicatedServers = true;
                settings.publishingDirectory = source;
                Task<string> Publish(string file) => FleabPublisher.PublishFolderAsync(source,
                    "My Game", "1.0", "Linux64", server: true, executableFiles: new[] { file });
                Assert.Throws<IOException>(() => Publish("bin/player").GetAwaiter().GetResult());
                settings.publishingDirectory = destination;
                Assert.Throws<IOException>(() => Publish("../escape").GetAwaiter().GetResult());
                Assert.Throws<IOException>(() => Publish("absent").GetAwaiter().GetResult());
                Assert.Throws<ArgumentException>(() => FleabPublisher.PublishFolderAsync(source,
                    "Game", "1", "../invalid").GetAwaiter().GetResult());
                Assert.Throws<ArgumentException>(() => FleabPublisher.PublishBuildAsync(null).GetAwaiter().GetResult());
                Assert.Throws<InvalidOperationException>(() => Task.Run(() => FleabPublisher.RetryAsync()).GetAwaiter().GetResult());

                using (var cancel = new CancellationTokenSource())
                using (var copying = new ManualResetEventSlim())
                {
                    var progress = new Callback { OnPhase = phase =>
                    {
                        if (phase != "Publishing") return;
                        copying.Set();
                        if (!cancel.Token.WaitHandle.WaitOne(10000)) throw new TimeoutException();
                    }};
                    var work = FleabPublisher.PublishFolderAsync(source, "My Game", "1.0", "Linux64",
                        server: true, executableFiles: new[] { "bin/player" }, progress: progress,
                        cancellationToken: cancel.Token);
                    try
                    {
                        Assert.IsTrue(copying.Wait(10000), work.Exception?.ToString());
                        Assert.Throws<InvalidOperationException>(() => Publish("other").GetAwaiter().GetResult());
                    }
                    finally { cancel.Cancel(); }
                    Assert.Catch<OperationCanceledException>(() => work.GetAwaiter().GetResult());
                    Assert.IsTrue(work.IsCanceled);
                    Assert.IsEmpty(Directory.GetFiles(destination));
                }

                string path = FleabPublisher.RetryAsync().GetAwaiter().GetResult();
                StringAssert.StartsWith("My%20Game_1.0_", Path.GetFileName(path));
                StringAssert.EndsWith("_Linux64_Server.tar.zst", path);
                TarZstd.Validate(path);
                using (var file = File.OpenRead(path))
                using (var stream = new DecompressionStream(file))
                using (var tar = new MemoryStream())
                {
                    stream.CopyTo(tar);
                    byte[] bytes = tar.ToArray();
                    string Name(int offset) => Encoding.ASCII.GetString(bytes, offset, 100).TrimEnd((char)0);
                    Assert.AreEqual("bin", Name(0));
                    Assert.AreEqual("bin/player", Name(512));
                    int mode = Convert.ToInt32(Encoding.ASCII.GetString(bytes, 612, 7), 8);
                    Assert.AreEqual(73, mode & 73);
                    Assert.AreEqual("notes.txt", Name(1536));
                }
                while (PublisherController.Busy) yield return null;
                PublisherController.Retry();
                while (PublisherController.Busy) yield return null;
                Assert.AreEqual(2, Directory.GetFiles(destination, "*.tar.zst").Length);
            }
            finally
            {
                EditorJsonUtility.FromJsonOverwrite(original, settings);
                if (prior == null) File.Delete(retryPath); else File.WriteAllBytes(retryPath, prior);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
