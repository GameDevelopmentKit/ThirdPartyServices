namespace ServiceImplementation.FirebaseServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Threading.Tasks;
    using UnityEngine;
    using UnityEngine.Networking;

    /// <summary>
    /// Looks up the newest published version of Google's Unity packages (Firebase, External Dependency Manager).
    /// Main source: Google's download page, which links every .tgz it serves, so a version found there can always be downloaded.
    /// Fallback: the GitHub "latest release" of the SDK repository (Google's old package registry no longer answers).
    /// </summary>
    public static class GooglePackageVersions
    {
        private const string ArchiveUrl = "https://developers.google.com/unity/archive";

        private static readonly Dictionary<string, string> GitHubLatestRelease = new()
        {
            { "com.google.firebase", "https://api.github.com/repos/firebase/firebase-unity-sdk/releases/latest" },
            { "com.google.external-dependency-manager", "https://api.github.com/repos/googlesamples/unity-jar-resolver/releases/latest" },
        };

        /// <summary>Newest version per package name; a package whose version could not be found is left out.</summary>
        public static async Task<Dictionary<string, string>> FetchLatestAsync(IEnumerable<string> packageNames)
        {
            var names  = packageNames.ToList();
            var result = new Dictionary<string, string>();

            var archive = await GetTextAsync(ArchiveUrl);
            if (archive != null)
            {
                foreach (var name in names)
                {
                    var latest = LatestIn(archive, name);
                    if (latest != null) result[name] = latest;
                }
            }

            foreach (var name in names.Where(n => !result.ContainsKey(n)))
            {
                var key = GitHubLatestRelease.Keys.FirstOrDefault(name.StartsWith);
                if (key == null) continue;
                var json = await GetTextAsync(GitHubLatestRelease[key]);
                var tag  = json == null ? null : Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9.]+)\"").Groups[1].Value;
                if (!string.IsNullOrEmpty(tag)) result[name] = tag;
            }

            return result;
        }

        /// <summary>True when <paramref name="candidate"/> is a higher version than <paramref name="current"/> (or current is not a version).</summary>
        public static bool IsNewer(string candidate, string current)
        {
            if (!Version.TryParse(candidate, out var a)) return false;
            return !Version.TryParse(current, out var b) || a > b;
        }

        private static string LatestIn(string archiveHtml, string packageName)
        {
            // Links look like .../<name>/<name>-14.2.0.tgz. Requiring the folder too keeps "firebase.app" from matching "firebase.app-check".
            var pattern = Regex.Escape($"/{packageName}/{packageName}-") + @"([0-9]+(?:\.[0-9]+)+)\.tgz";
            return Regex.Matches(archiveHtml, pattern)
                .Select(m => m.Groups[1].Value)
                .Where(v => Version.TryParse(v, out _))
                .OrderByDescending(Version.Parse)
                .FirstOrDefault();
        }

        private static async Task<string> GetTextAsync(string url)
        {
            using var request = UnityWebRequest.Get(url);
            request.timeout = 20;
            request.SetRequestHeader("User-Agent", "Unity-GDK-Manager");
            var operation = request.SendWebRequest();
            while (!operation.isDone) await Task.Delay(50);

            if (request.result == UnityWebRequest.Result.Success) return request.downloadHandler.text;
            Debug.LogWarning($"[GDK] Could not read {url}: {request.error}");
            return null;
        }
    }
}
