namespace ServiceImplementation.FirebaseServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using GameConfigs;
    using GameFoundation.Editor.Packages;
    using Newtonsoft.Json.Linq;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.UIElements;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// GDK Manager "Firebase > Setup" page: pick the Firebase products and SDK version, install them with one "Apply" click,
    /// and import google-services.json / GoogleService-Info.plist and check they match the app ids. Product settings have their own tabs.
    /// Found by the GDK Manager through <see cref="IGameConfigEditor"/>; the settings live in Resources/GameConfigs/FirebaseConfig.asset.
    /// </summary>
    public class FirebaseConfigEditor : BaseGameConfigEditor<FirebaseConfig>, IGdkMenuPages
    {
        private const string GoogleRegistryUrl = "https://dl.google.com/games/registry/unity/{0}/{0}-{1}.tgz";
        private const string AndroidFileName   = "google-services.json";
        private const string IOSFileName       = "GoogleService-Info.plist";

        private static readonly (FirebaseProduct product, string package, string label)[] Products =
        {
            (FirebaseProduct.Analytics, "com.google.firebase.analytics", "Analytics"),
            (FirebaseProduct.RemoteConfig, "com.google.firebase.remote-config", "Remote Config"),
            (FirebaseProduct.Crashlytics, "com.google.firebase.crashlytics", "Crashlytics"),
        };

        private SerializedObject    serializedConfig;
        private GdkPackageListView  packageList;
        private VisualElement       lfsBox;
        private VisualElement       configFileRows;

        protected override string ConfigName { get; } = nameof(FirebaseConfig);
        protected override string ConfigPath { get; } = "GameConfigs";

        private const string CrashlyticsPackage = "com.google.firebase.crashlytics";

        /// <summary>
        /// GDK Manager pages in the "Firebase" group: Setup (install + config files) and Crashlytics.
        /// Analytics and Remote Config pages come from their own editors.
        /// </summary>
        public IEnumerable<GdkMenuPage> Pages => new[]
        {
            new GdkMenuPage("Firebase/Setup", GdkMenuOrder.Firebase, this.LoadView)
            {
                Description = "Pick the Firebase products and SDK version, install them with one Apply, and import the platform config files.",
                Asset       = this.Config,
                Status      = this.SetupStatus,
            },
            new GdkMenuPage("Firebase/Crashlytics", GdkMenuOrder.Firebase + 30, this.BuildCrashlyticsPage)
            {
                Description = "Crash reports in the Firebase console.",
                Asset       = this.Config,
                Status      = this.CrashlyticsStatus,
            },
        };

        public override VisualElement LoadView()
        {
            this.serializedConfig ??= new SerializedObject(this.Config);

            // This page only installs Firebase; each product's settings are on its own page (Analytics, Remote Config, Crashlytics).
            var sdk = this.BuildSdkSection();
            sdk.Bind(this.serializedConfig);
            var configFiles = this.BuildConfigFileSection();
            configFiles.Bind(this.serializedConfig);
            this.Add(sdk);
            this.Add(configFiles);

            // Package Manager changes and file imports happen outside this view; redraw what depends on them when the page is shown again.
            this.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                this.RefreshAll();
                this.CheckLatest(false);
            });
            return this;
        }

        #region Pages

        /// <summary>Amber while packages wait for Apply or a config file is missing, red when a config file does not match the app id.</summary>
        private GdkPageStatus SetupStatus()
        {
            var android = FindAsset(AndroidFileName);
            var ios     = FindAsset(IOSFileName);
            if (android != null && !ReadGoogleServicesJson(android).packageNames.Contains(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android)))
                return GdkPageStatus.Error;
            if (ios != null && ReadGoogleServicePlist(ios).bundleId != PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS))
                return GdkPageStatus.Error;

            // Same rule as the package list: a wanted package not at its version, or an unwanted one still installed, waits for Apply.
            var packagesPending = this.GetPackages().Any(p =>
            {
                var installed = GdkPackageInstaller.GetInstalledVersion(p.Name);
                return p.Required || this.IsPackageSelected(p) ? installed != p.Version : installed != null;
            });
            return packagesPending || android == null || ios == null ? GdkPageStatus.Pending : GdkPageStatus.Ok;
        }

        private GdkPageStatus CrashlyticsStatus()
        {
            var installed = GdkPackageInstaller.GetInstalledVersion(CrashlyticsPackage);
            if (!this.Config.UseCrashlytics) return installed == null ? GdkPageStatus.None : GdkPageStatus.Pending;
            return installed == this.Config.SdkVersion ? GdkPageStatus.Ok : GdkPageStatus.Pending;
        }

        private VisualElement BuildCrashlyticsPage()
        {
            this.serializedConfig ??= new SerializedObject(this.Config);
            var page = new VisualElement();

            var install = Section("Package", "Crashlytics installs with the other Firebase packages: tick it here or on Firebase > Setup, then press Apply there.");
            var useField = new PropertyField(this.serializedConfig.FindProperty("useCrashlytics"), "Use Crashlytics");
            install.Add(useField);
            var statusRow = new VisualElement();
            install.Add(statusRow);
            var openSetup = new Button(() => GDKManagerEditor.Open("Firebase/Setup")) { text = "Open Firebase > Setup" };
            openSetup.style.alignSelf = Align.FlexStart;
            install.Add(openSetup);
            install.Bind(this.serializedConfig);
            page.Add(install);

            void RefreshStatus()
            {
                statusRow.Clear();
                var installed = GdkPackageInstaller.GetInstalledVersion(CrashlyticsPackage);
                var (text, state) = this.Config.UseCrashlytics
                    ? installed == null ? ("Not installed - press Apply on Firebase > Setup", "pending")
                    : installed == this.Config.SdkVersion ? ($"Installed {installed}", "ok")
                    : ($"{installed} - Apply updates it to {this.Config.SdkVersion}", "pending")
                    : installed == null ? ("Not used", "off") : ($"Installed {installed} - Apply removes it", "remove");

                var row = new VisualElement();
                row.AddToClassList("gdk-row");
                var name = new Label("Firebase Crashlytics");
                name.AddToClassList("gdk-row__label");
                row.Add(name);
                var status = new Label(text);
                status.AddToClassList("gdk-status");
                status.AddToClassList($"gdk-status--{state}");
                status.AddToClassList("gdk-row__value");
                row.Add(status);
                statusRow.Add(row);
            }

            useField.RegisterValueChangeCallback(_ =>
            {
                AssetDatabase.SaveAssetIfDirty(this.Config);
                this.packageList?.Refresh();
                RefreshStatus();
            });
            page.RegisterCallback<AttachToPanelEvent>(_ => RefreshStatus());

            page.Add(Section("Game setup",
                "Crashlytics starts with the Firebase app (IFirebaseAppService, started by any Firebase installer), so it needs no installer line of its own. " +
                "Uncaught exceptions and native crashes are sent on the next launch; check them in the Firebase console under Crashlytics."));
            return page;
        }

        #endregion

        #region SDK packages

        private VisualElement BuildSdkSection()
        {
            var section = Section("Firebase SDK",
                "Tick the products the game uses and press Apply: the matching Firebase packages (plus Firebase App and the External Dependency Manager) " +
                "are downloaded from Google, saved in the package folder and added to Packages/manifest.json. Unticked products are removed.");

            foreach (var field in new[] { "trackLatestVersion", "sdkVersion", "edmVersion", "packageFolder" })
            {
                var propertyField = new PropertyField(this.serializedConfig.FindProperty(field));
                propertyField.RegisterValueChangeCallback(_ => this.RefreshAll());
                section.Add(propertyField);
            }

            section.Add(this.BuildLatestVersionRow());

            this.packageList = new GdkPackageListView(this.GetPackages, () => this.Config.PackageFolder, this.IsPackageSelected, this.SetPackageSelected);
            section.Add(this.packageList);

            this.lfsBox = new VisualElement();
            section.Add(this.lfsBox);
            return section;
        }

        #region Latest version

        private const string LatestSessionKey   = "GDK.Firebase.LatestVersions"; // "sdk|edm|utc ticks", kept for the editor session
        private const string FirebaseAppPackage = "com.google.firebase.app";
        private const string EdmPackage         = "com.google.external-dependency-manager";
        private static readonly TimeSpan RecheckAfter = TimeSpan.FromHours(6);

        private Label  latestLabel;
        private Button useLatestButton;
        private Button checkButton;
        private bool   checking;

        private VisualElement BuildLatestVersionRow()
        {
            var row = new VisualElement();
            row.AddToClassList("gdk-row");
            this.latestLabel = new Label();
            this.latestLabel.AddToClassList("gdk-hint");
            this.latestLabel.AddToClassList("gdk-row__value");
            row.Add(this.latestLabel);
            this.useLatestButton = new Button(() => this.ApplyLatest(ReadCachedLatest())) { text = "Use latest" };
            row.Add(this.useLatestButton);
            this.checkButton = new Button(() => this.CheckLatest(true)) { text = "Check now" };
            row.Add(this.checkButton);
            return row;
        }

        /// <summary>Looks the newest versions up (once per <see cref="RecheckAfter"/> unless forced) and, when tracking is on, writes them into the config.</summary>
        private async void CheckLatest(bool force)
        {
            var cached = ReadCachedLatest();
            if (!force && cached.sdk != null && DateTime.UtcNow - cached.checkedAt < RecheckAfter)
            {
                this.OnLatestKnown(cached);
                return;
            }

            if (this.checking) return;
            this.checking = true;
            this.latestLabel.text = "Checking the newest Firebase version...";
            try
            {
                var found = await GooglePackageVersions.FetchLatestAsync(new[] { FirebaseAppPackage, EdmPackage });
                found.TryGetValue(FirebaseAppPackage, out var sdk);
                found.TryGetValue(EdmPackage, out var edm);
                if (sdk == null && edm == null)
                {
                    this.latestLabel.text = "Could not look up the newest version (offline?). The versions above are used.";
                    return;
                }

                cached = (sdk ?? cached.sdk, edm ?? cached.edm, DateTime.UtcNow);
                SessionState.SetString(LatestSessionKey, $"{cached.sdk}|{cached.edm}|{cached.checkedAt.Ticks}");
                this.OnLatestKnown(cached);
            }
            finally
            {
                this.checking = false;
            }
        }

        private void OnLatestKnown((string sdk, string edm, DateTime checkedAt) latest)
        {
            if (this.Config.TrackLatestVersion) this.ApplyLatest(latest);

            var newer = GooglePackageVersions.IsNewer(latest.sdk, this.Config.SdkVersion) || GooglePackageVersions.IsNewer(latest.edm, this.Config.EdmVersion);
            this.latestLabel.text = $"Newest: Firebase {latest.sdk ?? "?"}, EDM {latest.edm ?? "?"} (checked {latest.checkedAt.ToLocalTime():HH:mm})" +
                                    (newer ? " - newer than the versions above." : this.Config.TrackLatestVersion ? " - tracking it." : "");
            this.useLatestButton.style.display = newer ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void ApplyLatest((string sdk, string edm, DateTime checkedAt) latest)
        {
            // Only move forward: a lookup that returns an older version must not downgrade a version set by hand.
            var sdk = GooglePackageVersions.IsNewer(latest.sdk, this.Config.SdkVersion) ? latest.sdk : null;
            var edm = GooglePackageVersions.IsNewer(latest.edm, this.Config.EdmVersion) ? latest.edm : null;
            if (!this.Config.SetVersions(sdk, edm)) return;

            this.serializedConfig.Update();
            AssetDatabase.SaveAssetIfDirty(this.Config);
            Debug.Log($"[GDK] Firebase versions set to {this.Config.SdkVersion} (EDM {this.Config.EdmVersion}). Press Apply to install them.");
            this.packageList?.Refresh();
            this.useLatestButton.style.display = DisplayStyle.None;
        }

        private static (string sdk, string edm, DateTime checkedAt) ReadCachedLatest()
        {
            var parts = SessionState.GetString(LatestSessionKey, "").Split('|');
            if (parts.Length != 3 || !long.TryParse(parts[2], out var ticks)) return (null, null, DateTime.MinValue);
            return (NullIfEmpty(parts[0]), NullIfEmpty(parts[1]), new DateTime(ticks, DateTimeKind.Utc));
        }

        private static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        #endregion

        private IReadOnlyList<GdkTarballPackage> GetPackages()
        {
            var version  = this.Config.SdkVersion;
            var packages = new List<GdkTarballPackage>
            {
                Tarball("com.google.external-dependency-manager", "External Dependency Manager", this.Config.EdmVersion, true),
                Tarball("com.google.firebase.app", "Firebase App", version, true),
            };
            packages.AddRange(Products.Select(p => Tarball(p.package, p.label, version, false)));
            return packages;
        }

        private static GdkTarballPackage Tarball(string name, string label, string version, bool required) =>
            new(name, label, version, string.Format(GoogleRegistryUrl, name, version), required);

        private bool IsPackageSelected(GdkTarballPackage package) =>
            Products.Any(p => p.package == package.Name && this.Config.IsProductUsed(p.product));

        private void SetPackageSelected(GdkTarballPackage package, bool selected)
        {
            foreach (var product in Products.Where(p => p.package == package.Name)) this.Config.SetProductUsed(product.product, selected);
            this.serializedConfig.Update();
            AssetDatabase.SaveAssetIfDirty(this.Config);
        }

        /// <summary>Firebase App alone is a ~60 MB file: warn when the repository does not store the package folder with Git LFS.</summary>
        private void RefreshLfsHint()
        {
            this.lfsBox.Clear();
            var gitRoot = FindGitRoot();
            if (gitRoot == null) return;

            var folder = GdkPackageInstaller.GetPackageFolder(this.Config.PackageFolder);
            if (!Directory.Exists(folder) || !Directory.EnumerateFiles(folder, "*.tgz").Any()) return;

            var pattern        = ToGitPath(gitRoot, folder) + "/*.tgz";
            var attributesPath = Path.Combine(gitRoot, ".gitattributes");
            if (File.Exists(attributesPath) && File.ReadAllText(attributesPath).Contains(pattern)) return;

            var row = new VisualElement();
            row.AddToClassList("gdk-row");
            var hint = new Label("The .tgz files are large (Firebase App is ~60 MB). Store them with Git LFS so the repository stays small.");
            hint.AddToClassList("gdk-hint");
            hint.AddToClassList("gdk-row__value");
            row.Add(hint);
            row.Add(new Button(() =>
            {
                File.AppendAllText(attributesPath, $"{pattern} filter=lfs diff=lfs merge=lfs -text\n");
                Debug.Log($"[GDK] Added '{pattern}' to {attributesPath}. Run 'git lfs install' once per machine if you have not.");
                this.RefreshLfsHint();
            }) { text = "Track with Git LFS" });
            this.lfsBox.Add(row);
        }

        private static string FindGitRoot()
        {
            var dir = new DirectoryInfo(Path.GetFullPath(Path.Combine(Application.dataPath, "..")));
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git"))) return dir.FullName;
                dir = dir.Parent;
            }

            return null;
        }

        private static string ToGitPath(string gitRoot, string path) =>
            Path.GetRelativePath(gitRoot, path).Replace('\\', '/').Replace(" ", "[[:space:]]");

        #endregion

        #region Config files

        private VisualElement BuildConfigFileSection()
        {
            var section = Section("Config files",
                "Download google-services.json (Android) and GoogleService-Info.plist (iOS) from the Firebase console (Project settings > Your apps) and import them here. " +
                "Their app ids must match the Player Settings ids, or Firebase will not start on that platform.");
            section.Add(new PropertyField(this.serializedConfig.FindProperty("configFileFolder")));
            this.configFileRows = new VisualElement();
            section.Add(this.configFileRows);
            return section;
        }

        private void RefreshConfigFiles()
        {
            this.configFileRows.Clear();

            var androidId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            var iosId     = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS);

            var android = FindAsset(AndroidFileName);
            var ios     = FindAsset(IOSFileName);
            var (androidProject, androidIds) = android == null ? (null, null) : ReadGoogleServicesJson(android);
            var (iosProject, iosId2)         = ios == null ? (null, null) : ReadGoogleServicePlist(ios);

            this.configFileRows.Add(this.ConfigFileRow("Android", AndroidFileName, android, androidProject,
                android == null ? null : androidIds.Contains(androidId) ? null : $"has no client for '{androidId}' (it has {string.Join(", ", androidIds)})"));
            this.configFileRows.Add(this.ConfigFileRow("iOS", IOSFileName, ios, iosProject,
                ios == null ? null : iosId2 == iosId ? null : $"is for '{iosId2}', Player Settings use '{iosId}'"));

            if (androidProject != null && iosProject != null && androidProject != iosProject)
            {
                var warning = new Label($"The two files are from different Firebase projects ({androidProject} / {iosProject}).");
                warning.AddToClassList("gdk-status");
                warning.AddToClassList("gdk-status--error");
                this.configFileRows.Add(warning);
            }
        }

        private VisualElement ConfigFileRow(string platform, string fileName, string assetPath, string project, string problem)
        {
            var row = new VisualElement();
            row.AddToClassList("gdk-row");

            var label = new Label(platform);
            label.AddToClassList("gdk-row__label");
            row.Add(label);

            var text = assetPath == null ? $"{fileName} missing"
                : problem != null ? $"{fileName} {problem}"
                : $"{assetPath} (project {project})";
            var status = new Label(text) { tooltip = assetPath ?? fileName };
            status.AddToClassList("gdk-status");
            status.AddToClassList(assetPath == null ? "gdk-status--pending" : problem != null ? "gdk-status--error" : "gdk-status--ok");
            status.AddToClassList("gdk-row__value");
            row.Add(status);

            if (assetPath != null) row.Add(new Button(() => EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(assetPath))) { text = "Show" });
            row.Add(new Button(() => this.ImportConfigFile(fileName, assetPath)) { text = assetPath == null ? "Import..." : "Replace..." });
            return row;
        }

        private void ImportConfigFile(string fileName, string existingAssetPath)
        {
            var source = EditorUtility.OpenFilePanel($"Select {fileName}", "", Path.GetExtension(fileName).TrimStart('.'));
            if (string.IsNullOrEmpty(source)) return;
            if (Path.GetFileName(source) != fileName)
            {
                EditorUtility.DisplayDialog("Firebase", $"Firebase only reads a file named exactly '{fileName}'.", "OK");
                return;
            }

            // Replace in place so there is never a second copy (Firebase would pick one of them at random).
            var target = existingAssetPath ?? $"{this.Config.ConfigFileFolder.TrimEnd('/')}/{fileName}";
            var full   = Path.GetFullPath(Path.Combine(Application.dataPath, "..", target));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.Copy(source, full, true);
            AssetDatabase.ImportAsset(target);
            this.RefreshConfigFiles();
        }

        private static string FindAsset(string fileName) =>
            AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(fileName), new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(path => Path.GetFileName(path) == fileName);

        private static (string project, List<string> packageNames) ReadGoogleServicesJson(string assetPath)
        {
            try
            {
                var json  = JObject.Parse(File.ReadAllText(assetPath));
                var names = json["client"]?.Select(c => c["client_info"]?["android_client_info"]?["package_name"]?.ToString()).Where(n => n != null).ToList();
                return (json["project_info"]?["project_id"]?.ToString(), names ?? new List<string>());
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[GDK] Could not read {assetPath}: {e.Message}");
                return ("?", new List<string>());
            }
        }

        private static (string project, string bundleId) ReadGoogleServicePlist(string assetPath)
        {
            var text = File.ReadAllText(assetPath);
            string Value(string key) => Regex.Match(text, $"<key>{key}</key>\\s*<string>(.*?)</string>").Groups[1].Value;
            return (Value("PROJECT_ID"), Value("BUNDLE_ID"));
        }

        #endregion

        private void RefreshAll()
        {
            this.packageList?.Refresh();
            if (this.lfsBox != null) this.RefreshLfsHint();
            if (this.configFileRows != null) this.RefreshConfigFiles();
        }

        private static VisualElement Section(string title, string hint)
        {
            var section = new VisualElement();
            section.AddToClassList("gdk-section");
            var label = new Label(title);
            label.AddToClassList("gdk-section__title");
            section.Add(label);
            if (!string.IsNullOrEmpty(hint)) section.Add(Hint(hint));
            return section;
        }

        private static Label Hint(string text)
        {
            var label = new Label(text);
            label.AddToClassList("gdk-hint");
            return label;
        }
    }
}
