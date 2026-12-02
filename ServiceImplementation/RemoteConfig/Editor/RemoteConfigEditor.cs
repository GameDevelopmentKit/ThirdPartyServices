namespace ServiceImplementation.FireBaseRemoteConfig.Editor
{
    using System;
    using GameFoundation.Editor.Packages;
    using UnityEditor;
    using UnityEditor.UIElements;
    using UnityEngine.UIElements;
    using Zenject;

    /// <summary>
    /// GDK Manager "Firebase > Remote Config" page: which provider the build uses, how long start-up waits for the fetch, the keys the game reads,
    /// and in Play Mode the value each key has this session. The provider SDK is installed from the "Firebase > Setup" page.
    /// Settings live in Resources/GameConfigs/RemoteConfigFetchConfig.asset.
    /// </summary>
    public class RemoteConfigEditor : BaseGameConfigEditor<RemoteConfigFetchConfig>
    {
        private const string FirebaseRemoteConfigPackage = "com.google.firebase.remote-config";
        private const string FirebaseProviderType        = "ServiceImplementation.FireBaseRemoteConfig.FirebaseRemoteConfigMobile, 3rd.RemoteConfig";

        private SerializedObject serializedConfig;
        private VisualElement    providerRows;
        private VisualElement    liveValues;

        protected override string ConfigName { get; } = nameof(RemoteConfigFetchConfig);
        protected override string ConfigPath { get; } = "GameConfigs";
        public override    string TabName    => "Remote Config";

        public override string MenuPath        => "Firebase/Remote Config";
        public override int    MenuOrder       => GdkMenuOrder.Firebase + 20;
        public override string MenuDescription => "Which provider the build uses, how long start-up waits for the fetch, and the keys the game reads.";

        /// <summary>Menu dot: green when Firebase Remote Config is installed and compiled, amber while it waits to compile, none when not installed.</summary>
        public override Func<GdkPageStatus> MenuStatus => () =>
            GdkPackageInstaller.GetInstalledVersion(FirebaseRemoteConfigPackage) == null ? GdkPageStatus.None
            : Type.GetType(FirebaseProviderType) != null ? GdkPageStatus.Ok
            : GdkPageStatus.Pending;

        public override VisualElement LoadView()
        {
            this.serializedConfig = new SerializedObject(this.Config);

            var provider = Section("Provider", "Remote Config uses Firebase when the Firebase Remote Config package is installed " +
                                               "(Firebase > Setup: tick Remote Config, Apply). Without it, every key returns its default value.");
            this.providerRows = new VisualElement();
            provider.Add(this.providerRows);
            this.Add(provider);

            var fetch = Section("Fetch", "The loading screen waits for fresh values at most this long, then continues with the defaults.");
            fetch.Add(new PropertyField(this.serializedConfig.FindProperty("fetchTimeoutSeconds")));
            fetch.Add(new PropertyField(this.serializedConfig.FindProperty("waitOnFirstLaunch")));
            fetch.Bind(this.serializedConfig);
            this.Add(fetch);

            var keys = Section("Keys", "Every key the game reads, with its default. Add the same keys in the Firebase console (Remote Config).");
            var keyList = new PropertyField(this.serializedConfig.FindProperty("keys"));
            keyList.RegisterValueChangeCallback(_ => this.RefreshLiveValues());
            keys.Add(keyList);
            keys.Bind(this.serializedConfig);
            this.liveValues = new VisualElement();
            keys.Add(this.liveValues);
            this.Add(keys);

            this.Add(Section("Game setup",
                "Project installer: RemoteConfigServicesInstaller.Install(this.Container);  Loading screen: await remoteConfigLoader.FetchAsync(); " +
                "then read values with IRemoteConfig (GetRemoteConfigStringValue / Bool / Int / Float)."));

            this.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                EditorApplication.playModeStateChanged += this.OnPlayModeChanged;
                this.Refresh();
            });
            this.RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.playModeStateChanged -= this.OnPlayModeChanged);
            return this;
        }

        private void OnPlayModeChanged(PlayModeStateChange _) => this.Refresh();

        private void Refresh()
        {
            this.RefreshProvider();
            this.RefreshLiveValues();
        }

        private void RefreshProvider()
        {
            this.providerRows.Clear();
            var installed = GdkPackageInstaller.GetInstalledVersion(FirebaseRemoteConfigPackage);
            var active    = Type.GetType(FirebaseProviderType) != null;

            this.providerRows.Add(Row("Firebase Remote Config",
                installed == null ? "Not installed - Firebase > Setup: tick Remote Config, then Apply" : $"Installed {installed}",
                installed == null ? "pending" : "ok"));
            this.providerRows.Add(Row("Provider in this build",
                active ? "Firebase" : installed == null ? "None - keys return their defaults" : "Firebase installed but not compiled yet (wait for Unity to recompile)",
                active ? "ok" : "pending"));
        }

        /// <summary>In Play Mode, shows what each listed key returns this session (fetched value, cached value or default).</summary>
        private void RefreshLiveValues()
        {
            if (this.liveValues == null) return;
            this.liveValues.Clear();

            if (!EditorApplication.isPlaying)
            {
                this.liveValues.Add(Hint("Enter Play Mode to see each key's value for this session here."));
                return;
            }

            var container    = ProjectContext.HasInstance ? ProjectContext.Instance.Container : null;
            var remoteConfig = container?.TryResolve<IRemoteConfig>();
            if (remoteConfig == null)
            {
                this.liveValues.Add(Hint("No IRemoteConfig in the project container: add RemoteConfigServicesInstaller to the project installer."));
                return;
            }

            this.liveValues.Add(Row("This session", remoteConfig.IsConfigFetchedSucceed ? "Fetched" : "Not fetched (defaults or last cached values)",
                remoteConfig.IsConfigFetchedSucceed ? "ok" : "pending"));
            foreach (var key in this.Config.Keys)
            {
                if (string.IsNullOrEmpty(key.key)) continue;
                var value = remoteConfig.GetRemoteConfigStringValue(key.key, key.defaultValue);
                this.liveValues.Add(Row(key.key, value == key.defaultValue ? $"{value} (default)" : value, value == key.defaultValue ? "off" : "ok"));
            }

            var refresh = new Button(this.RefreshLiveValues) { text = "Refresh values" };
            this.liveValues.Add(refresh);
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

        private static VisualElement Row(string name, string value, string state)
        {
            var row = new VisualElement();
            row.AddToClassList("gdk-row");
            var nameLabel = new Label(name);
            nameLabel.AddToClassList("gdk-row__label");
            row.Add(nameLabel);
            var valueLabel = new Label(value);
            valueLabel.AddToClassList("gdk-status");
            valueLabel.AddToClassList($"gdk-status--{state}");
            valueLabel.AddToClassList("gdk-row__value");
            row.Add(valueLabel);
            return row;
        }
    }
}
