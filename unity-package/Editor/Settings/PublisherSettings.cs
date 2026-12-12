using UnityEditor;

namespace Fleab.Publisher
{
    [FilePath("ProjectSettings/FleabSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class PublisherSettings : ScriptableSingleton<PublisherSettings>
    {
        public bool automaticPublishing;
        // Missing fields in older project assets mean neither type is excluded.
        public bool excludeGameClients;
        public bool excludeDedicatedServers;
        public bool AnyBuildType => !excludeGameClients || !excludeDedicatedServers;
        public bool Allows(bool server) => server ? !excludeDedicatedServers : !excludeGameClients;
        public string publishingDirectory = "";
        public string buildNameOverride = "";
        public void Persist() => Save(true);
    }
}
