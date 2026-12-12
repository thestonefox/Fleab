using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fleab.Publisher.Tests
{
    public sealed class BuildIntegrationTests
    {
        [UnityTest]
        public IEnumerator NormalBuildCallbackManualPublishAndAutomaticPublish()
        {
            if (Environment.GetEnvironmentVariable("FLEAB_BUILD_TESTS") != "1")
                Assert.Ignore("Set FLEAB_BUILD_TESTS=1 to run actual Windows player builds in an isolated project.");
            if (Application.platform != RuntimePlatform.WindowsEditor) Assert.Ignore("This smoke build targets the Windows Editor.");
            string targetName = Environment.GetEnvironmentVariable("FLEAB_BUILD_TARGET") ?? "Windows64";
            var target = targetName == "Linux64" ? BuildTarget.StandaloneLinux64 : targetName == "macOS" ? BuildTarget.StandaloneOSX : BuildTarget.StandaloneWindows64;
            string root = Path.GetFullPath("FleabAcceptance");
            string entry = targetName == "Linux64" ? "FleabTest.x86_64" : targetName == "macOS" ? "FleabTest.app" : "FleabTest.exe";
            string output = Path.Combine(root, targetName, "output", entry);
            string published = Path.Combine(root, "published");
            Directory.CreateDirectory(Path.GetDirectoryName(output)); Directory.CreateDirectory(published);
            var settings = PublisherSettings.instance;
            const string asset = "ProjectSettings/FleabSettings.asset";
            if (!File.Exists(asset) || !File.ReadAllText(asset).Contains("excludeGameClients:"))
            {
                Assert.IsTrue(settings.Allows(false), "New and legacy projects must allow game clients");
                Assert.IsTrue(settings.Allows(true), "New and legacy projects must allow dedicated servers");
            }
            bool oldClients = settings.excludeGameClients, oldServers = settings.excludeDedicatedServers;
            const string retryPath = "Library/Fleab/last-explicit.json";
            byte[] prior = File.Exists(retryPath) ? File.ReadAllBytes(retryPath) : null;
            bool oldEnabled = settings.automaticPublishing; string oldDirectory = settings.publishingDirectory;
            string oldName = settings.buildNameOverride;
            try
            {
                File.Delete(retryPath);
                settings.excludeGameClients = false;
                settings.excludeDedicatedServers = true;
                settings.automaticPublishing = false; settings.publishingDirectory = published; settings.buildNameOverride = "Fleab_Test";
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject("Camera", typeof(Camera));
                EditorSceneManager.SaveScene(scene, "Assets/FleabAcceptance.unity");
                var options = new BuildPlayerOptions { scenes = new[] { "Assets/FleabAcceptance.unity" }, locationPathName = output, target = target, subtarget = (int)StandaloneBuildSubtarget.Player, options = BuildOptions.Development };
                var report = BuildPipeline.BuildPlayer(options);
                Assert.AreEqual(BuildResult.Succeeded, report.summary.result);
                Assert.IsFalse(PublisherController.Busy, "Disabled publishing must not start");
                const string recordPath = "Library/Fleab/last-build.json";
                Assert.IsTrue(File.Exists(recordPath));
                string original = File.ReadAllText(recordPath);
                settings.excludeGameClients = true;
                settings.excludeDedicatedServers = false;
                settings.automaticPublishing = true;
                settings.buildNameOverride = "Ignored";
                new SuccessfulBuildHook().OnPostprocessBuild(report);
                Assert.IsFalse(PublisherController.Busy);
                Assert.AreEqual(original, File.ReadAllText(recordPath));
                Assert.IsNull(SuccessfulBuildHook.Capture(report, JsonUtility.FromJson<BuildRecord>(original)));
                Assert.Throws<IOException>(() => PublisherController.LastRecord(),
                    "Neither history nor the saved client may bypass the server-only filter");
                if (Application.isBatchMode)
                {
                    LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("No successful desktop build matches"));
                    Assert.IsTrue(EditorApplication.ExecuteMenuItem("Tools/Fleab/Retry Publish"));
                    Assert.IsFalse(PublisherController.Busy);
                }
                Assert.AreEqual(original, File.ReadAllText(recordPath));
                settings.automaticPublishing = false;
                settings.excludeDedicatedServers = true;
                settings.buildNameOverride = "Explicit";
                var requested = FleabPublisher.PublishBuildAsync(report);
                while (!requested.IsCompleted) yield return null;
                string explicitPath = requested.GetAwaiter().GetResult();
                StringAssert.StartsWith("Explicit_", Path.GetFileName(explicitPath));
                Assert.IsTrue(File.Exists(explicitPath));
                Assert.AreEqual(original, File.ReadAllText(recordPath));
                Assert.Throws<IOException>(() => PublisherController.LastRecord());
                while (PublisherController.Busy) yield return null;
                settings.excludeGameClients = false;
                settings.excludeDedicatedServers = true;
                settings.automaticPublishing = false;
                settings.buildNameOverride = "Fleab_Test";
#if UNITY_6000_6_OR_NEWER
                File.Delete(recordPath); // Exercise BuildHistory recovery.
#endif
                int before = Directory.GetFiles(published, "*.tar.zst").Length;
                PublisherController.PublishLast();
                double deadline = EditorApplication.timeSinceStartup + 180;
                while (PublisherController.Busy && EditorApplication.timeSinceStartup < deadline) yield return null;
                Assert.IsFalse(PublisherController.Busy, "Manual publish timed out");
                Assert.AreEqual(before + 1, Directory.GetFiles(published, "*.tar.zst").Length);
                settings.automaticPublishing = true;
                report = BuildPipeline.BuildPlayer(options);
                Assert.AreEqual(BuildResult.Succeeded, report.summary.result);
                Assert.IsTrue(PublisherController.Busy,
                    "Automatic publishing must start before another editor update");
                string active = File.ReadAllText(recordPath);
                settings.excludeGameClients = true;
                new SuccessfulBuildHook().OnPostprocessBuild(report);
                Assert.IsTrue(PublisherController.Busy);
                Assert.AreEqual(active, File.ReadAllText(recordPath));
                // Block the editor test thread deliberately: the filesystem
                // worker must publish even when no editor updates are serviced.
                var backgroundDeadline = DateTime.UtcNow.AddSeconds(180);
                while (Directory.GetFiles(published, "*.tar.zst").Length < before + 2
                    && DateTime.UtcNow < backgroundDeadline)
                    System.Threading.Thread.Sleep(25);
                Assert.AreEqual(before + 2, Directory.GetFiles(published, "*.tar.zst").Length,
                    "Automatic publishing must finish without editor updates or focus");
                yield return null; yield return null;
                deadline = EditorApplication.timeSinceStartup + 180;
                while (PublisherController.Busy && EditorApplication.timeSinceStartup < deadline) yield return null;
                Assert.AreEqual(before + 2, Directory.GetFiles(published, "*.tar.zst").Length);
                Assert.IsTrue(File.Exists(output) || Directory.Exists(output), "Unity output must remain intact");
                foreach (string archive in Directory.GetFiles(published, "*.tar.zst")) TarZstd.Validate(archive);
            }
            finally
            {
                if (prior == null) File.Delete(retryPath); else File.WriteAllBytes(retryPath, prior);
                settings.excludeGameClients = oldClients; settings.excludeDedicatedServers = oldServers;
                settings.automaticPublishing = oldEnabled; settings.publishingDirectory = oldDirectory; settings.buildNameOverride = oldName;
            }
        }
    }
}
