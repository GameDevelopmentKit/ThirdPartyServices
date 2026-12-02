namespace Core.AnalyticServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Text.RegularExpressions;
    using Core.AnalyticServices.CommonEvents;
    using Core.AnalyticServices.Data;
    using UnityEditor;
    using UnityEngine;
    using Utilities.Extension;

    /// <summary>How the Firebase tracker handles an event class.</summary>
    public enum AnalyticsEventKind
    {
        /// <summary>Sent under its snake_case class name with its public fields and properties as parameters.</summary>
        Sent,
        /// <summary>Never sent to Firebase (see <c>AnalyticsStarter.IgnoredEvents</c>).</summary>
        Ignored,
        /// <summary>The tracker turns it into a different Firebase event (e.g. ad revenue into <c>ad_impression</c>).</summary>
        Mapped,
        /// <summary>Name and parameters are chosen at runtime (<see cref="CustomEvent"/>).</summary>
        Custom,
    }

    public sealed class AnalyticsParamInfo
    {
        public string Name;          // C# member name
        public string FirebaseName;  // snake_case name sent to Firebase
        public string TypeName;
        public bool   SentAsText;    // not a Firebase number/string type: the tracker sends it as JSON text
        public string Summary;
    }

    public sealed class AnalyticsEventInfo
    {
        public Type                     Type;
        public string                   FirebaseName;
        public AnalyticsEventKind       Kind;
        public string                   Note;
        public bool                     IsGame;      // declared in the game's Assets, not in a package
        public string                   Summary;
        public string                   SourcePath;  // absolute path, null until sources are indexed
        public int                      SourceLine;
        public List<AnalyticsParamInfo> Params   = new();
        public List<string>             Problems = new();

        public string ClassName => this.Type.Name;
    }

    /// <summary>
    /// Every <see cref="IEvent"/> class in the project, described the way the Firebase tracker will send it
    /// (event name, parameters, value types) and checked against Firebase's naming rules.
    /// Mirrors <c>BaseTracker</c>: the event name is the class name in snake_case, the parameters are the public fields and properties.
    /// </summary>
    public static class AnalyticsEventCatalog
    {
        private const int MaxNameLength   = 40;
        private const int MaxParameters   = 25;
        private const string IgnoredSource = "ServiceImplementation.FirebaseServices.AnalyticsStarter, 3rd.Firebase";

        private static readonly Regex NamePattern = new("^[a-zA-Z][a-zA-Z0-9_]*$");

        private static readonly string[] ReservedPrefixes = { "firebase_", "google_", "ga_" };

        // Event names Firebase collects itself and refuses from the app.
        private static readonly HashSet<string> ReservedEventNames = new()
        {
            "ad_activeview", "ad_click", "ad_exposure", "ad_query", "ad_reward", "adunit_exposure", "app_background", "app_clear_data",
            "app_exception", "app_remove", "app_store_refund", "app_store_subscription_cancel", "app_store_subscription_convert",
            "app_store_subscription_renew", "app_uninstall", "app_update", "app_upgrade", "dynamic_link_app_open", "dynamic_link_app_update",
            "dynamic_link_first_open", "error", "firebase_campaign", "first_open", "first_visit", "in_app_purchase", "notification_dismiss",
            "notification_foreground", "notification_open", "notification_receive", "os_update", "session_start", "session_start_with_rollout",
            "user_engagement",
        };

        // Events a tracker sends under another name; kept next to the rule that defines them (FirebaseAnalyticTracker.CustomEventDelegates).
        private static readonly Dictionary<Type, (string name, string note)> Mapped = new()
        {
            { typeof(AdsRevenueEvent), ("ad_impression", "Sent as Firebase's ad_impression event (ad_platform, ad_source, ad_unit_name, ad_format, placement, value, currency).") },
        };

        private static readonly HashSet<Type> FirebaseValueTypes = new() { typeof(string), typeof(long), typeof(int), typeof(double), typeof(float) };

        /// <summary>All event classes from the loaded assemblies (reflection only, fast). Call <see cref="IndexSources"/> for docs and file locations.</summary>
        public static List<AnalyticsEventInfo> Build()
        {
            var ignored = (Type.GetType(IgnoredSource)?.GetField("IgnoredEvents")?.GetValue(null) as Type[]) ?? Array.Empty<Type>();
            var gameAssemblies = new HashSet<string>(CompilationAssemblies("Assets/"));

            return TypeCache.GetTypesDerivedFrom<IEvent>()
                .Where(t => t.IsClass && !t.IsAbstract && !t.IsGenericTypeDefinition)
                .Select(t => Describe(t, ignored, gameAssemblies))
                .OrderBy(e => e.IsGame ? 0 : 1)
                .ThenBy(e => e.ClassName)
                .ToList();
        }

        private static AnalyticsEventInfo Describe(Type type, Type[] ignored, HashSet<string> gameAssemblies)
        {
            var info = new AnalyticsEventInfo
            {
                Type         = type,
                FirebaseName = type.Name.ToSnakeCase(),
                IsGame       = gameAssemblies.Contains(type.Assembly.GetName().Name),
            };

            if (type == typeof(CustomEvent))
            {
                info.Kind         = AnalyticsEventKind.Custom;
                info.FirebaseName = "(EventName)";
                info.Note         = "Name and parameters are set when it is created: new CustomEvent { EventName = \"...\", EventProperties = ... }. " +
                                    "The same naming rules apply; the live log checks them.";
                return info;
            }

            if (Mapped.TryGetValue(type, out var mapped))
            {
                info.Kind         = AnalyticsEventKind.Mapped;
                info.FirebaseName = mapped.name;
                info.Note         = mapped.note;
            }
            else if (ignored.Contains(type))
            {
                info.Kind = AnalyticsEventKind.Ignored;
                info.Note = "Not sent to Firebase: Firebase measures sessions and engagement itself (AnalyticsStarter.IgnoredEvents).";
            }

            foreach (var member in Members(type))
            {
                var valueType = member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
                info.Params.Add(new AnalyticsParamInfo
                {
                    Name         = member.Name,
                    FirebaseName = member.Name.ToSnakeCase(),
                    TypeName     = TypeName(valueType),
                    SentAsText   = !FirebaseValueTypes.Contains(valueType),
                });
            }

            if (info.Kind == AnalyticsEventKind.Sent) info.Problems.AddRange(Check(info.FirebaseName, info.Params.Select(p => p.FirebaseName).ToList()));
            if (type.IsNotPublic || type.IsNestedPrivate) info.Note = (info.Note == null ? "" : info.Note + " ") + "Internal: only its own module can send it.";
            return info;
        }

        /// <summary>Same members BaseTracker turns into parameters: public fields, then public properties (instance and static).</summary>
        public static IEnumerable<MemberInfo> Members(Type type) =>
            type.GetFields().Cast<MemberInfo>().Concat(type.GetProperties().Where(p => p.GetIndexParameters().Length == 0));

        /// <summary>The event and parameters the way BaseTracker builds them from an event object (for the live log).</summary>
        public static (string name, Dictionary<string, object> data) ToFirebase(IEvent trackedEvent)
        {
            if (trackedEvent is CustomEvent custom) return (custom.EventName, custom.EventProperties);

            var data = new Dictionary<string, object>();
            foreach (var member in Members(trackedEvent.GetType()))
            {
                try
                {
                    data[member.Name.ToSnakeCase()] = member is FieldInfo f ? f.GetValue(trackedEvent) : ((PropertyInfo)member).GetValue(trackedEvent);
                }
                catch (Exception e)
                {
                    data[member.Name.ToSnakeCase()] = $"<{e.GetType().Name}>";
                }
            }

            return (trackedEvent.GetType().Name.ToSnakeCase(), data);
        }

        /// <summary>Firebase's naming rules for an event name and its parameter names.</summary>
        public static List<string> Check(string eventName, IReadOnlyList<string> paramNames)
        {
            var problems = new List<string>();
            CheckName("Event name", eventName, problems);
            if (eventName != null && ReservedEventNames.Contains(eventName)) problems.Add($"Event name '{eventName}' is reserved by Firebase.");
            if (paramNames.Count > MaxParameters) problems.Add($"{paramNames.Count} parameters: Firebase keeps at most {MaxParameters}.");
            foreach (var name in paramNames) CheckName($"Parameter '{name}'", name, problems);
            return problems;
        }

        /// <summary>Parameter values longer than Firebase's limit are cut (100 characters).</summary>
        public static string CheckValue(string paramName, object value) =>
            value is string s && s.Length > 100 ? $"Parameter '{paramName}' is {s.Length} characters; Firebase keeps 100." : null;

        private static void CheckName(string what, string name, List<string> problems)
        {
            if (string.IsNullOrEmpty(name))
            {
                problems.Add($"{what} is empty.");
                return;
            }

            if (name.Length > MaxNameLength) problems.Add($"{what} is {name.Length} characters (max {MaxNameLength}).");
            if (!NamePattern.IsMatch(name)) problems.Add($"{what} must start with a letter and use only letters, digits and _.");
            if (ReservedPrefixes.Any(name.StartsWith)) problems.Add($"{what} starts with a prefix Firebase reserves (firebase_, google_, ga_).");
        }

        private static string TypeName(Type type)
        {
            if (Nullable.GetUnderlyingType(type) is { } inner) return TypeName(inner) + "?";
            if (!type.IsGenericType) return type.Name;
            return $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
        }

        private static IEnumerable<string> CompilationAssemblies(string rootPrefix) =>
            UnityEditor.Compilation.CompilationPipeline.GetAssemblies()
                .Where(a => a.sourceFiles.Any(f => f.StartsWith(rootPrefix, StringComparison.Ordinal)))
                .Select(a => a.name);

        #region Sources

        private static readonly Regex ClassPattern  = new(@"\b(?:class|struct)\s+(\w+)");
        private static readonly Regex MemberPattern = new(@"^\s*public\s+(?:static\s+|readonly\s+|virtual\s+|override\s+)*[\w<>\[\],\.\?\s]+?\s+(\w+)\s*(?:;|=|\{|=>)");
        private static readonly Regex TagPattern    = new(@"<see\s+cref=""([^""]+)""\s*/>|<[^>]+>");

        /// <summary>The project's .cs files that can declare or send events: Assets and the packages kept in the project's Packages folder.</summary>
        public static List<string> SourceFiles()
        {
            var root  = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var files = new List<string>();
            files.AddRange(Directory.EnumerateFiles(Application.dataPath, "*.cs", SearchOption.AllDirectories));
            var packages = Path.Combine(root, "Packages");
            if (Directory.Exists(packages))
                foreach (var dir in Directory.EnumerateDirectories(packages))
                    files.AddRange(Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories));
            return files;
        }

        /// <summary>Fills in each event's file, line and /// summary, and its members' summaries, from the source files.</summary>
        public static void IndexSources(List<AnalyticsEventInfo> events, IEnumerable<string> files)
        {
            var byName = events.GroupBy(e => e.ClassName).ToDictionary(g => g.Key, g => g.ToList());

            foreach (var file in files)
            {
                string text;
                try
                {
                    text = File.ReadAllText(file);
                }
                catch (IOException)
                {
                    continue;
                }

                if (!text.Contains("IEvent") && !byName.Keys.Any(text.Contains)) continue;

                var lines   = text.Split('\n');
                var docs    = new List<string>();
                List<AnalyticsEventInfo> current = null;
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].Trim();
                    if (line.StartsWith("///"))
                    {
                        docs.Add(line.Substring(3).Trim());
                        continue;
                    }

                    if (line.Length == 0 || line.StartsWith("[")) continue;

                    var classMatch = ClassPattern.Match(line);
                    if (classMatch.Success && !line.StartsWith("//"))
                    {
                        current = byName.TryGetValue(classMatch.Groups[1].Value, out var found) && line.Contains(":") ? found : null;
                        if (current != null)
                            foreach (var info in current.Where(e => e.SourcePath == null))
                            {
                                info.SourcePath = file;
                                info.SourceLine = i + 1;
                                info.Summary    = CleanDoc(docs);
                            }
                    }
                    else if (current != null && docs.Count > 0)
                    {
                        var member = MemberPattern.Match(line);
                        if (member.Success)
                            foreach (var param in current.SelectMany(e => e.Params).Where(p => p.Name == member.Groups[1].Value && p.Summary == null))
                                param.Summary = CleanDoc(docs);
                    }

                    docs.Clear();
                }
            }

            // Inherited members are documented on the base class: copy those summaries down.
            foreach (var info in events)
            foreach (var param in info.Params.Where(p => p.Summary == null))
                param.Summary = events.Where(e => e.Type != info.Type && e.Type.IsAssignableFrom(info.Type))
                    .SelectMany(e => e.Params).FirstOrDefault(p => p.Name == param.Name && p.Summary != null)?.Summary;
        }

        private static string CleanDoc(List<string> docs)
        {
            var text = string.Join(" ", docs.Where(d => !d.StartsWith("<param") && !d.StartsWith("<returns")));
            var summaryEnd = text.IndexOf("</summary>", StringComparison.Ordinal);
            if (summaryEnd >= 0) text = text.Substring(0, summaryEnd);
            text = TagPattern.Replace(text, m => m.Groups[1].Success ? m.Groups[1].Value.Split('.').Last() : "");
            text = Regex.Replace(text, @"\s+", " ").Trim();
            return text.Length == 0 ? null : text;
        }

        /// <summary>Lines in the given runtime files (Editor folders skipped) that create the event (<c>new Name(</c>, <c>new Name {</c>) or name its type.</summary>
        public static List<(string file, int line, string text)> FindUsages(Type type, IEnumerable<string> files)
        {
            var pattern = new Regex($@"new\s+{Regex.Escape(type.Name)}\s*[\(\{{]|<{Regex.Escape(type.Name)}>|typeof\({Regex.Escape(type.Name)}\)");
            var result  = new List<(string, int, string)>();
            var editorFolder = $"{Path.DirectorySeparatorChar}Editor{Path.DirectorySeparatorChar}";
            foreach (var file in files)
            {
                // Editor code (tools like this one) never sends events in a build.
                if (file.Replace('/', Path.DirectorySeparatorChar).Contains(editorFolder)) continue;

                string text;
                try
                {
                    text = File.ReadAllText(file);
                }
                catch (IOException)
                {
                    continue;
                }

                if (!text.Contains(type.Name)) continue;
                var lines = text.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                    if (pattern.IsMatch(lines[i]) && !lines[i].TrimStart().StartsWith("//"))
                        result.Add((file, i + 1, lines[i].Trim()));
            }

            return result;
        }

        #endregion
    }
}
