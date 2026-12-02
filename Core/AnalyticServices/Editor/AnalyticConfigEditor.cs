namespace Core.AnalyticServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using Core.AnalyticServices.CommonEvents;
    using GameFoundation.Editor.Packages;
    using Newtonsoft.Json.Linq;
    using ServiceImplementation.Configs.Editor;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.UIElements;
    using UnityEditorInternal;
    using UnityEngine;
    using UnityEngine.UIElements;
    using Zenject;
    using Debug = UnityEngine.Debug;

    /// <summary>
    /// GDK Manager pages for analytics, in the "Firebase" group:
    /// <list type="bullet">
    /// <item>"Analytics": install state, logging settings, the events tracked this Play session, Firebase DebugView and the other trackers.</item>
    /// <item>"Analytics Events": every event class in the project as Firebase will receive it, checked against Firebase's naming rules.</item>
    /// </list>
    /// Settings live in Resources/GameConfigs/AnalyticConfig.asset.
    /// </summary>
    public class AnalyticConfigEditor : BaseGameConfigEditor<AnalyticConfig>, IGdkMenuPages
    {
        private const string FirebaseAnalyticsPackage = "com.google.firebase.analytics";
        private const string FirebaseSdkType          = "Firebase.Analytics.FirebaseAnalytics, Firebase.Analytics";
        private const string InstallerCall            = "FirebaseAnalyticsInstaller.Install";
        private const string EventsPagePath           = "Firebase/Analytics Events";

        /// <summary>Other analytics SDKs this module has a tracker for: each needs its package and its scripting symbol.</summary>
        private static readonly (string label, string field, string symbol, string package, string url)[] OtherTrackers =
        {
            ("Adjust", "isAdjustEnabled", "ADJUST", "com.theone.adjust", "https://github.com/The1Studio/adjust.git?path=Assets/Adjust#"),
            ("AppsFlyer", "isAppsflyerEnabled", "APPSFLYER", "com.theone.appsflyer-unity-plugin", "https://github.com/The1Studio/appsflyer.git?path=Assets/AppsFlyer#"),
            ("ByteBrew", "isByteBrewEnabled", "BYTEBREW", "com.bytebrew.unitysdk", AnalyticConfig.ByteBrewPackageGitURL),
        };

        private readonly AnalyticsEventLog log = new();

        private SerializedObject         serializedConfig;
        private List<AnalyticsEventInfo> events;       // reflection only, built on first use
        private List<string>             sourceFiles;  // project .cs files, read when a page needs docs or usages
        private bool                     sourcesIndexed;
        private bool?                    installerFound;

        protected override string ConfigName { get; } = "AnalyticConfig";
        protected override string ConfigPath { get; } = "GameConfigs";

        public IEnumerable<GdkMenuPage> Pages => new[]
        {
            new GdkMenuPage("Firebase/Analytics", GdkMenuOrder.Firebase + 10, this.BuildOverviewPage)
            {
                Description = "Install state, logging, the events tracked this Play session, Firebase DebugView and the other analytics SDKs.",
                Asset       = this.Config,
                Status      = this.OverviewStatus,
            },
            new GdkMenuPage(EventsPagePath, GdkMenuOrder.Firebase + 15, this.BuildEventsPage)
            {
                Description = "Every analytics event class in the project, as Firebase will receive it (event name, parameters), checked against Firebase's naming rules.",
                Asset       = this.Config,
                Status      = this.EventsStatus,
            },
        };

        public override VisualElement LoadView()
        {
            foreach (var page in this.Pages) this.Add(page.Build());
            return this;
        }

        private List<AnalyticsEventInfo> Events => this.events ??= AnalyticsEventCatalog.Build();

        private int ProblemCount => this.Events.Count(e => e.Problems.Count > 0);

        private void EnsureSources()
        {
            if (this.sourcesIndexed) return;
            this.sourceFiles ??= AnalyticsEventCatalog.SourceFiles();
            AnalyticsEventCatalog.IndexSources(this.Events, this.sourceFiles);
            this.sourcesIndexed = true;
        }

        private GdkPageStatus OverviewStatus()
        {
            if (GdkPackageInstaller.GetInstalledVersion(FirebaseAnalyticsPackage) == null) return GdkPageStatus.None;
            if (Type.GetType(FirebaseSdkType) == null) return GdkPageStatus.Pending;
            return this.installerFound == false ? GdkPageStatus.Pending : GdkPageStatus.Ok;
        }

        private GdkPageStatus EventsStatus() => this.ProblemCount > 0 ? GdkPageStatus.Error : GdkPageStatus.Ok;

        #region Overview page

        private VisualElement BuildOverviewPage()
        {
            this.serializedConfig ??= new SerializedObject(this.Config);
            var page = new VisualElement();

            // Status
            var status = Section("Status", null);
            var statusRows = new VisualElement();
            status.Add(statusRows);
            page.Add(status);

            // Settings
            var settings = Section("Logging", null);
            settings.Add(new PropertyField(this.serializedConfig.FindProperty("debugMode"), "Log events to the Console"));
            settings.Add(Hint("Writes every event the trackers send (name and parameters) to the Console. Use it while testing; keep it off in builds."));
            settings.Add(new PropertyField(this.serializedConfig.FindProperty("firebaseStrictMode"), "Drop invalid events"));
            settings.Add(Hint("Firebase rejects events and parameters whose names break its rules (letters, digits and _, start with a letter, max 40 characters). " +
                              "When on, such events are logged as errors and not sent; when off, they are sent anyway and Firebase drops what it cannot use."));
            settings.Bind(this.serializedConfig);
            page.Add(settings);

            // Live events
            var live = Section("Events this session", null);
            var liveBody = new VisualElement();
            live.Add(liveBody);
            page.Add(live);

            // DebugView
            page.Add(this.BuildDebugViewSection());

            // Other trackers
            var trackers = Section("Other analytics SDKs",
                "Trackers for other SDKs ship with this module but stay off until their package and scripting symbol are added. " +
                "Enable adds both (and asks first); each SDK then needs its keys in this config's Inspector.");
            var trackerRows = new VisualElement();
            trackers.Add(trackerRows);
            page.Add(trackers);

            void RefreshStatic()
            {
                this.RefreshStatusRows(statusRows);
                this.RefreshTrackerRows(trackerRows);
            }

            var liveDirty = true;
            this.log.Changed += () => liveDirty = true;
            page.schedule.Execute(() =>
            {
                this.log.Update();
                if (!liveDirty) return;
                liveDirty = false;
                this.RefreshLive(liveBody);
            }).Every(300);

            page.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                RefreshStatic();
                liveDirty = true;
            });
            return page;
        }

        private void RefreshStatusRows(VisualElement rows)
        {
            rows.Clear();
            var installed = GdkPackageInstaller.GetInstalledVersion(FirebaseAnalyticsPackage);
            rows.Add(Row("Firebase Analytics",
                installed == null ? "Not installed - Firebase > Setup: tick Analytics, then Apply" : $"Installed {installed}",
                installed == null ? "pending" : "ok"));

            if (installed != null)
            {
                var compiled = Type.GetType(FirebaseSdkType) != null;
                rows.Add(Row("SDK in this build", compiled ? "Compiled" : "Installed but not compiled yet (wait for Unity to recompile)", compiled ? "ok" : "pending"));
            }

            this.installerFound ??= FindInstallerCall();
            rows.Add(Row("Project installer",
                this.installerFound == true ? $"{InstallerCall}(Container) found" : $"Add {InstallerCall}(this.Container) to the project installer",
                this.installerFound == true ? "ok" : "pending"));

            var problems = this.ProblemCount;
            var game     = this.Events.Count(e => e.IsGame);
            var eventsRow = Row("Events",
                $"{this.Events.Count} event classes ({game} in the game)" + (problems > 0 ? $", {problems} break Firebase's naming rules" : ""),
                problems > 0 ? "error" : "ok");
            eventsRow.Add(new Button(() => GDKManagerEditor.Open(EventsPagePath)) { text = "Open list" });
            rows.Add(eventsRow);
        }

        private static bool FindInstallerCall()
        {
            var scripts = Path.Combine(Application.dataPath, "Scripts");
            var root    = Directory.Exists(scripts) ? scripts : Application.dataPath;
            return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Any(file => File.ReadAllText(file).Contains(InstallerCall));
        }

        private void RefreshLive(VisualElement body)
        {
            body.Clear();
            if (!EditorApplication.isPlaying)
            {
                body.Add(Hint("Enter Play Mode: every event the game tracks shows here as Firebase will receive it, with naming problems marked. " +
                              "Events from the very first frame (before the project container exists) are missed."));
                return;
            }

            var toolbar = new VisualElement();
            toolbar.AddToClassList("gdk-row");
            var state = new Label(this.log.IsListening ? $"Listening - {this.log.Entries.Count} event(s)" : "Waiting for the project container...");
            state.AddToClassList("gdk-hint");
            state.AddToClassList("gdk-row__value");
            toolbar.Add(state);
            toolbar.Add(new Button(this.SendTestEvent) { text = "Send test event", tooltip = "Tracks a CustomEvent 'gdk_test_event' through every tracker" });
            toolbar.Add(new Button(this.log.Clear) { text = "Clear" });
            body.Add(toolbar);

            foreach (var entry in this.log.Entries.Take(40))
            {
                var row = new VisualElement();
                row.AddToClassList("gdk-log-row");
                var time = new Label(entry.Time.ToString("HH:mm:ss"));
                time.AddToClassList("gdk-log-row__time");
                row.Add(time);
                var name = new Label(entry.Name) { tooltip = entry.Type.FullName };
                name.AddToClassList("gdk-log-row__name");
                if (entry.Problems.Count > 0) name.AddToClassList("gdk-status--error");
                row.Add(name);
                var parameters = new Label(entry.Problems.Count > 0 ? string.Join(" ", entry.Problems) : entry.Parameters)
                {
                    tooltip = entry.Parameters,
                };
                parameters.AddToClassList("gdk-log-row__params");
                row.Add(parameters);
                body.Add(row);
            }
        }

        private void SendTestEvent()
        {
            var services = ProjectContext.HasInstance ? ProjectContext.Instance.Container.TryResolve<IAnalyticServices>() : null;
            if (services == null)
            {
                Debug.LogWarning("[GDK] No IAnalyticServices in the project container: add FirebaseAnalyticsInstaller to the project installer.");
                return;
            }

            services.Track(new CustomEvent
            {
                EventName       = "gdk_test_event",
                EventProperties = new Dictionary<string, object> { ["source"] = "gdk_manager", ["sent_at"] = DateTime.Now.ToString("HH:mm:ss") },
            });
        }

        #endregion

        #region DebugView

        private VisualElement BuildDebugViewSection()
        {
            var section = Section("Firebase DebugView",
                "Events normally reach the Firebase console after up to a day. DebugView (Firebase console > Analytics > DebugView) shows them " +
                "within seconds from a device in debug mode. Turn it on for the Android device connected by USB, then run the game on it.");

            var row = new VisualElement();
            row.AddToClassList("gdk-row");
            var appId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            var label = new Label($"Android app: {appId}");
            label.AddToClassList("gdk-row__value");
            row.Add(label);
            var result = new Label();
            result.AddToClassList("gdk-hint");
            row.Add(new Button(() => result.text = RunAdb($"shell setprop debug.firebase.analytics.app {appId}", "DebugView on for")) { text = "Turn on" });
            row.Add(new Button(() => result.text = RunAdb("shell setprop debug.firebase.analytics.app .none.", "DebugView off for")) { text = "Turn off" });
            section.Add(row);
            section.Add(result);
            section.Add(Hint("iOS: in Xcode, Product > Scheme > Edit Scheme > Run > Arguments, add -FIRDebugEnabled (and -FIRDebugDisabled to stop)."));
            return section;
        }

        /// <summary>Runs adb with the arguments; returns a one-line result for the page.</summary>
        private static string RunAdb(string arguments, string successText)
        {
            var adb = FindAdb();
            try
            {
                var devices = Run(adb, "devices").Split('\n').Skip(1).Select(l => l.Trim()).Where(l => l.EndsWith("device")).ToList();
                if (devices.Count == 0) return "No Android device connected (adb devices lists none; check USB debugging).";

                var output = Run(adb, arguments);
                return string.IsNullOrWhiteSpace(output)
                    ? $"{successText} {devices.Count} device(s). Restart the game on the device."
                    : output.Trim();
            }
            catch (Exception e)
            {
                return $"Could not run adb ({adb}): {e.Message}";
            }
        }

        private static string Run(string exe, string arguments)
        {
            using var process = Process.Start(new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute        = false,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                CreateNoWindow         = true,
            });
            if (process == null) throw new InvalidOperationException("adb did not start");
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            if (!process.WaitForExit(10000)) process.Kill();
            return output;
        }

        /// <summary>adb from the Android SDK Unity uses (Preferences > External Tools), else the one bundled with Unity, else the PATH.</summary>
        private static string FindAdb()
        {
            var exe = Application.platform == RuntimePlatform.WindowsEditor ? "adb.exe" : "adb";
            var settings = Type.GetType("UnityEditor.Android.AndroidExternalToolsSettings, UnityEditor.Android.Extensions");
            var roots = new[]
            {
                settings?.GetProperty("sdkRootPath")?.GetValue(null) as string,
                EditorPrefs.GetString("AndroidSdkRoot"),
                Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK"),
            };

            return roots.Where(r => !string.IsNullOrEmpty(r))
                       .Select(r => Path.Combine(r, "platform-tools", exe))
                       .FirstOrDefault(File.Exists)
                   ?? exe;
        }

        #endregion

        #region Other trackers

        private void RefreshTrackerRows(VisualElement rows)
        {
            rows.Clear();
            var manifest = ReadManifestDependencies();
            foreach (var tracker in OtherTrackers)
            {
                var hasPackage = manifest.ContainsKey(tracker.package);
                var hasSymbol  = HasSymbol(tracker.symbol);
                var (text, state) = hasPackage && hasSymbol ? ("On", "ok")
                    : hasPackage || hasSymbol ? ($"Half set up ({(hasPackage ? "package" : "symbol " + tracker.symbol)} only)", "pending")
                    : ("Not used", "off");

                var row = Row(tracker.label, text, state);
                var enable = !(hasPackage && hasSymbol);
                row.Add(new Button(() =>
                {
                    this.SetTracker(tracker, enable);
                    this.RefreshTrackerRows(rows);
                }) { text = enable ? "Enable" : "Disable" });
                rows.Add(row);
            }
        }

        private void SetTracker((string label, string field, string symbol, string package, string url) tracker, bool enable)
        {
            var message = enable
                ? $"Add the {tracker.label} package ({tracker.package}) to Packages/manifest.json and the {tracker.symbol} scripting symbol?"
                : $"Remove the {tracker.label} package ({tracker.package}) from Packages/manifest.json and the {tracker.symbol} scripting symbol?";
            if (!EditorUtility.DisplayDialog($"{(enable ? "Enable" : "Disable")} {tracker.label}", message, enable ? "Enable" : "Disable", "Cancel")) return;

            this.serializedConfig ??= new SerializedObject(this.Config);
            this.serializedConfig.Update();
            var flag = this.serializedConfig.FindProperty(tracker.field);
            if (flag != null)
            {
                flag.boolValue = enable;
                this.serializedConfig.ApplyModifiedProperties();
                AssetDatabase.SaveAssetIfDirty(this.Config);
            }

            EditorUtils.SetDefineSymbol(tracker.symbol, enable);
            EditorUtils.ModifyPackage(enable, tracker.package, tracker.url);
        }

        private static bool HasSymbol(string symbol) =>
            PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android).Split(';').Contains(symbol) ||
            PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.iOS).Split(';').Contains(symbol);

        private static Dictionary<string, string> ReadManifestDependencies()
        {
            try
            {
                var path = Path.Combine(Application.dataPath, "..", "Packages", "manifest.json");
                var deps = JObject.Parse(File.ReadAllText(path))["dependencies"] as JObject;
                return deps?.Properties().ToDictionary(p => p.Name, p => p.Value.ToString()) ?? new Dictionary<string, string>();
            }
            catch (Exception)
            {
                return new Dictionary<string, string>();
            }
        }

        #endregion

        #region Events page

        private VisualElement BuildEventsPage()
        {
            var page = new VisualElement();
            var expanded = new HashSet<Type>();
            var countLabels = new Dictionary<Type, Label>();
            var search = "";
            var problemsOnly = false;

            var toolbar = new VisualElement();
            toolbar.AddToClassList("gdk-row");
            var searchField = new ToolbarSearchField();
            searchField.AddToClassList("gdk-events-search");
            toolbar.Add(searchField);
            var problemsToggle = new Toggle("Problems only");
            problemsToggle.AddToClassList("gdk-events-toggle");
            toolbar.Add(problemsToggle);
            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            toolbar.Add(spacer);
            var rescan = new Button { text = "Rescan", tooltip = "Read the source files again (docs, file locations)" };
            toolbar.Add(rescan);
            page.Add(toolbar);

            var summary = new Label();
            summary.AddToClassList("gdk-hint");
            page.Add(summary);
            var list = new VisualElement();
            page.Add(list);

            void Rebuild()
            {
                this.EnsureSources();
                list.Clear();
                countLabels.Clear();

                var all      = this.Events;
                var problems = all.Count(e => e.Problems.Count > 0);
                summary.text = $"{all.Count} event classes: {all.Count(e => e.IsGame)} in the game, {all.Count(e => !e.IsGame)} from packages. " +
                               (problems > 0 ? $"{problems} break Firebase's naming rules." : "All follow Firebase's naming rules.") +
                               (EditorApplication.isPlaying ? " The x count is how often each was tracked this Play session." : "");

                var shown = all.Where(e => (!problemsOnly || e.Problems.Count > 0) && Matches(e, search)).ToList();
                AddGroup("Game events", shown.Where(e => e.IsGame).ToList(),
                    "The game has no event classes yet. Add a class implementing IEvent (Core.AnalyticServices.Data) with public fields for its " +
                    "parameters, and send it with IAnalyticServices.Track(new MyEvent { ... }). It shows here with its Firebase name.");
                AddGroup("Package events", shown.Where(e => !e.IsGame).ToList(), "No package event matches.");
            }

            void AddGroup(string title, List<AnalyticsEventInfo> items, string emptyHint)
            {
                var header = new Label($"{title} ({items.Count})");
                header.AddToClassList("gdk-section__title");
                header.AddToClassList("gdk-events-group");
                list.Add(header);
                if (items.Count == 0)
                {
                    if (search.Length == 0 && !problemsOnly) list.Add(Hint(emptyHint));
                    return;
                }

                foreach (var info in items) list.Add(this.EventRow(info, expanded, countLabels));
            }

            searchField.RegisterValueChangedCallback(evt =>
            {
                search = (evt.newValue ?? "").Trim().ToLowerInvariant();
                Rebuild();
            });
            problemsToggle.RegisterValueChangedCallback(evt =>
            {
                problemsOnly = evt.newValue;
                Rebuild();
            });
            rescan.clicked += () =>
            {
                this.events         = null;
                this.sourceFiles    = null;
                this.sourcesIndexed = false;
                Rebuild();
            };

            var countsDirty = false;
            this.log.Changed += () => countsDirty = true;
            page.schedule.Execute(() =>
            {
                this.log.Update();
                if (!countsDirty) return;
                countsDirty = false;
                foreach (var (type, label) in countLabels) SetCount(label, this.log.CountOf(type));
            }).Every(500);

            page.RegisterCallback<AttachToPanelEvent>(_ => Rebuild());
            return page;
        }

        private static bool Matches(AnalyticsEventInfo info, string search) =>
            search.Length == 0
            || info.ClassName.ToLowerInvariant().Contains(search)
            || info.FirebaseName.ToLowerInvariant().Contains(search)
            || (info.Summary ?? "").ToLowerInvariant().Contains(search)
            || info.Params.Any(p => p.FirebaseName.Contains(search));

        private VisualElement EventRow(AnalyticsEventInfo info, HashSet<Type> expanded, Dictionary<Type, Label> countLabels)
        {
            var item = new VisualElement();
            item.AddToClassList("gdk-event");

            var header = new VisualElement();
            header.AddToClassList("gdk-event__header");
            var arrow = new Label();
            arrow.AddToClassList("gdk-menu-item__arrow");
            header.Add(arrow);
            var className = new Label(info.ClassName) { tooltip = info.Type.FullName };
            className.AddToClassList("gdk-event__class");
            header.Add(className);
            var firebaseName = new Label(info.Kind == AnalyticsEventKind.Ignored ? "not sent" : info.FirebaseName);
            firebaseName.AddToClassList("gdk-event__name");
            header.Add(firebaseName);
            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            header.Add(spacer);

            var count = Badge("", "off");
            countLabels[info.Type] = count;
            SetCount(count, this.log.CountOf(info.Type));
            header.Add(count);
            if (info.Problems.Count > 0) header.Add(Badge(info.Problems.Count == 1 ? "1 problem" : $"{info.Problems.Count} problems", "error"));
            if (info.Kind != AnalyticsEventKind.Sent) header.Add(Badge(info.Kind.ToString(), info.Kind == AnalyticsEventKind.Ignored ? "off" : "info"));
            header.Add(Badge(info.Params.Count == 1 ? "1 param" : $"{info.Params.Count} params", "off"));
            item.Add(header);

            var details = new VisualElement();
            details.AddToClassList("gdk-event__details");
            item.Add(details);

            void Show(bool open)
            {
                arrow.text = open ? "▾" : "▸";
                details.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
                if (open && details.childCount == 0) this.FillDetails(details, info);
            }

            header.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0) return;
                if (!expanded.Remove(info.Type)) expanded.Add(info.Type);
                Show(expanded.Contains(info.Type));
            });
            Show(expanded.Contains(info.Type));
            return item;
        }

        private void FillDetails(VisualElement details, AnalyticsEventInfo info)
        {
            if (info.Summary != null) details.Add(Hint(info.Summary));
            if (info.Note != null) details.Add(Hint(info.Note));
            foreach (var problem in info.Problems)
            {
                var label = new Label(problem);
                label.AddToClassList("gdk-status");
                label.AddToClassList("gdk-status--error");
                details.Add(label);
            }

            if (info.Params.Count > 0)
            {
                var table = new VisualElement();
                table.AddToClassList("gdk-param-table");
                foreach (var param in info.Params)
                {
                    var row = new VisualElement();
                    row.AddToClassList("gdk-param-row");
                    var name = new Label(param.FirebaseName) { tooltip = $"C# member: {param.Name}" };
                    name.AddToClassList("gdk-param-row__name");
                    row.Add(name);
                    var type = new Label(param.TypeName);
                    type.AddToClassList("gdk-param-row__type");
                    if (param.SentAsText)
                    {
                        type.AddToClassList("gdk-status--pending");
                        type.tooltip = "Not a Firebase number or string type: sent as JSON text.";
                    }

                    row.Add(type);
                    var doc = new Label(param.Summary ?? "");
                    doc.AddToClassList("gdk-param-row__doc");
                    row.Add(doc);
                    table.Add(row);
                }

                details.Add(table);
            }

            var buttons = new VisualElement();
            buttons.AddToClassList("gdk-row");
            var usages = new VisualElement();
            if (info.SourcePath != null)
                buttons.Add(new Button(() => InternalEditorUtility.OpenFileAtLineExternal(info.SourcePath, info.SourceLine)) { text = "Open script" });
            buttons.Add(new Button(() => this.ShowUsages(usages, info)) { text = "Find usages" });
            details.Add(buttons);
            details.Add(usages);
        }

        private void ShowUsages(VisualElement container, AnalyticsEventInfo info)
        {
            container.Clear();
            this.sourceFiles ??= AnalyticsEventCatalog.SourceFiles();
            var found = AnalyticsEventCatalog.FindUsages(info.Type, this.sourceFiles)
                .Where(u => !(u.file == info.SourcePath && u.line == info.SourceLine)).ToList();
            if (found.Count == 0)
            {
                container.Add(Hint("Not created anywhere in Assets or the project's packages: nothing sends this event."));
                return;
            }

            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..")) + Path.DirectorySeparatorChar;
            foreach (var (file, line, text) in found.Take(30))
            {
                var link = new Button(() => InternalEditorUtility.OpenFileAtLineExternal(file, line))
                {
                    text    = $"{file.Replace(root, "").Replace('\\', '/')}:{line}   {text}",
                    tooltip = "Open in the code editor",
                };
                link.AddToClassList("gdk-usage");
                container.Add(link);
            }

            if (found.Count > 30) container.Add(Hint($"...and {found.Count - 30} more."));
        }

        private static void SetCount(Label label, int count)
        {
            label.text          = $"x{count}";
            label.tooltip       = "Times tracked this Play session";
            label.style.display = count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            label.EnableInClassList("gdk-badge--ok", count > 0);
        }

        #endregion

        #region UI helpers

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

        private static Label Badge(string text, string kind)
        {
            var badge = new Label(text);
            badge.AddToClassList("gdk-badge");
            badge.AddToClassList($"gdk-badge--{kind}");
            return badge;
        }

        #endregion
    }
}
