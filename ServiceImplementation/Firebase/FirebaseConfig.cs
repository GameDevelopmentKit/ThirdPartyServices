namespace ServiceImplementation.FirebaseServices
{
    using GameConfigs;
    using UnityEngine;

    /// <summary>
    /// Firebase settings edited in the GDK Manager "Firebase" pages: which Firebase SDK version and products the project uses,
    /// and where the downloaded SDK packages and the google-services files are kept.
    /// The tab installs the ticked products with one click; nothing here is read at runtime except <see cref="LogInitialization"/>.
    /// </summary>
    public class FirebaseConfig : ScriptableObject, IGameConfig
    {
        [Tooltip("When on, the GDK Manager looks up the newest Firebase and External Dependency Manager versions and sets the fields below to them, " +
                 "so Apply always installs the latest. Turn it off to pin the versions below.")]
        [SerializeField] private bool trackLatestVersion = true;

        [Tooltip("Firebase Unity SDK version (all Firebase packages share it). See https://developers.google.com/unity/archive")]
        [SerializeField] private string sdkVersion = "14.2.0";

        [Tooltip("External Dependency Manager version, required by every Firebase package to resolve the Android/iOS native libraries.")]
        [SerializeField] private string edmVersion = "1.2.190";

        [Tooltip("Folder, relative to the Unity project root, the downloaded .tgz packages are kept in. Commit it: manifest.json points at these files.")]
        [SerializeField] private string packageFolder = "Packages/GoogleDependency";

        [Tooltip("Assets folder google-services.json and GoogleService-Info.plist are copied into by the tab.")]
        [SerializeField] private string configFileFolder = "Assets";

        [SerializeField] private bool useAnalytics = true;
        [SerializeField] private bool useRemoteConfig;
        [SerializeField] private bool useCrashlytics;

        [Tooltip("Log the Firebase start-up result.")]
        [SerializeField] private bool logInitialization = true;

        public bool   TrackLatestVersion => this.trackLatestVersion;
        public string SdkVersion        => this.sdkVersion;
        public string EdmVersion        => this.edmVersion;
        public string PackageFolder     => this.packageFolder;
        public string ConfigFileFolder  => this.configFileFolder;
        public bool   UseAnalytics      => this.useAnalytics;
        public bool   UseRemoteConfig   => this.useRemoteConfig;
        public bool   UseCrashlytics    => this.useCrashlytics;
        public bool   LogInitialization => this.logInitialization;

#if UNITY_EDITOR
        /// <summary>Sets the SDK versions (null keeps a value). Returns true when something changed.</summary>
        public bool SetVersions(string sdk, string edm)
        {
            var changed = false;
            if (!string.IsNullOrEmpty(sdk) && sdk != this.sdkVersion) { this.sdkVersion = sdk; changed = true; }
            if (!string.IsNullOrEmpty(edm) && edm != this.edmVersion) { this.edmVersion = edm; changed = true; }
            if (changed) UnityEditor.EditorUtility.SetDirty(this);
            return changed;
        }

        public void SetProductUsed(FirebaseProduct product, bool used)
        {
            switch (product)
            {
                case FirebaseProduct.Analytics:    this.useAnalytics    = used; break;
                case FirebaseProduct.RemoteConfig: this.useRemoteConfig = used; break;
                case FirebaseProduct.Crashlytics:  this.useCrashlytics  = used; break;
            }

            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif

        public bool IsProductUsed(FirebaseProduct product) => product switch
        {
            FirebaseProduct.Analytics    => this.useAnalytics,
            FirebaseProduct.RemoteConfig => this.useRemoteConfig,
            FirebaseProduct.Crashlytics  => this.useCrashlytics,
            _                            => false,
        };
    }

    /// <summary>Firebase products the GDK Manager can install.</summary>
    public enum FirebaseProduct
    {
        Analytics,
        RemoteConfig,
        Crashlytics,
    }
}
