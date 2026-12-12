# Fleab Publisher

Open **Tools > Fleab > Settings**, choose a local or mounted network publishing
directory, and enable automatic publishing. Build normally with Build Profiles.
Fleab packages successful desktop players and Dedicated Servers as `.tar.zst`.

Under **Build types to publish**, **Game clients** and **Dedicated servers**
both start checked, including in existing projects. Clear either to skip that
Unity subtarget, or clear both to stop automatic capture. Skipped builds leave
the last eligible build and any active publication alone.

Leave Build name override empty to use Product Name. Version comes from Player
Settings. Output is discovered from the completed BuildReport; no output path
setting or custom Build button is required.

**Publish Last Build** works with automatic publishing disabled. **Retry
Publish** uses the existing successful output after a compression/share failure.
Both commands apply the current filters to automatically captured builds
and Unity history. Explicit requests and their retries bypass the filters.
Unity's original output and older archives remain intact.

Settings live in `ProjectSettings/FleabSettings.asset`. Last-build retry records
live in `Library/Fleab/`. Unity 6.6 BuildHistory can recover an absent record.
Packaging uses bundled managed libraries; users do not install TAR/Zstandard.

See the repository's `docs/publisher.md` and `docs/archive-format.md` for output
discovery, metadata, naming rules, history recovery and platform limitations.

## Editor API

Set **Publish folder** in Fleab settings. Disable automatic publishing if
your own pipeline decides when to publish. Put scripts in an Editor folder.
For a custom Editor assembly, reference `Fleab.Publisher.Editor` in its
assembly definition. Call these methods on Unity's Editor thread.

### Publish a completed build

Keep the successful client report while building other players into separate
folders. Pass that report to this method once the pipeline is ready. Fleab
uses the report's output files, subtarget, architecture and build time, plus
the current name override or product name and Player Settings version.

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using Fleab.Publisher;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class PublishPlayer
{
    public static async Task<string> RunAsync(BuildReport client,
        CancellationToken token = default)
    {
        var progress = new Progress<(string phase, float fraction)>(p =>
            Debug.Log($"{p.phase} {p.fraction:P0}"));
        string archive = await FleabPublisher.PublishBuildAsync(client, progress, token);
        Debug.Log($"Published {archive}");
        return archive;
    }
}
```

### Publish an assembled folder

This example expects a prepared `Builds/Release` directory in the project.
Its contents go directly into the archive, including all subdirectories.
Keep the destination outside the source. Use the platform of the player
Fleab should deploy. Valid tokens are `Windows64`, `WindowsARM64`, `Linux64`,
`LinuxARM64`, `macOS`, `macOS64` and `macOSARM64`. Set `server: true` for
a dedicated server archive. The timestamp comes from the UTC request time.

```csharp
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Fleab.Publisher;
using UnityEditor;
using UnityEngine;

public static class PublishRelease
{
    public static Task<string> RunAsync(CancellationToken token = default) =>
        FleabPublisher.PublishFolderAsync(
            Path.GetFullPath("Builds/Release"),
            PlayerSettings.productName, PlayerSettings.bundleVersion,
            platform: "Windows64", server: false,
            executableFiles: new[] { "servers/linux/Game.x86_64" },
            cancellationToken: token);

    [MenuItem("Build/Publish release folder")]
    public static async void Publish()
    {
        try { Debug.Log(await RunAsync()); }
        catch (OperationCanceledException) { Debug.Log("Publication cancelled."); }
        catch (Exception error) { Debug.LogException(error); }
    }

    // Unity -batchmode -projectPath <project> -executeMethod PublishRelease.Batch -quit
    public static void Batch() => Debug.Log(RunAsync().GetAwaiter().GetResult());
}
```

Use exact relative paths with forward slashes in the optional
`executableFiles` array. Fleab adds execute bits to those regular files in
the TAR, including when packaging on Windows. Missing paths, directories
and links are rejected. The originals keep their permissions. A folder
with multiple players still has one deployment target. If launch detection
is ambiguous, set the executable override in the desktop profile.

### Completion and retries

- Await each request before starting another. A concurrent API request
  fails with `InvalidOperationException`. Success returns the final archive
  path after validation and publication. API errors propagate to the caller.
- Pass a `CancellationToken` and cancel its source to stop before the final
  rename. Cancellation raises `OperationCanceledException` and cleans up
  temporary files. A completed rename counts as success.
- Progress reports a phase and a fraction from 0 to 1 within that phase.
  Construct `Progress<T>` on the Editor thread for Unity callbacks. Custom
  `IProgress<T>` implementations receive reports on the worker thread.
- For a synchronous batch entry point, wait directly on the Fleab task as
  shown above. The worker finishes without Editor updates. Avoid blocking
  on an async wrapper that needs to resume on the Editor thread.
- After a failed copy, fix the destination and call
  `string archive = await FleabPublisher.RetryAsync();` or use **Retry Publish**.
  Fleab saves the explicit request in `Library/Fleab/last-explicit.json`
  before starting the worker. Keep the source files intact. Retry reuses
  the original metadata, top-level entries and executable list, reads the
  files again and uses the current destination. A new explicit request
  replaces this record. Starting a normal publication clears it and returns
  **Retry Publish** to filtered build selection. **Publish Last Build**
  always uses filtered builds.
