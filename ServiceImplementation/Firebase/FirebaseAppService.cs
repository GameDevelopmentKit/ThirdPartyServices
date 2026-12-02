namespace ServiceImplementation.FirebaseServices
{
    using System;
    using System.Threading.Tasks;
    using UnityEngine;

    /// <summary>
    /// Starts the Firebase app once for every Firebase product (Analytics, Remote Config, Crashlytics...).
    /// Firebase has to finish its dependency check before any product is used, and the check must not run twice at the same time,
    /// so products wait on <see cref="WhenReady"/> instead of starting Firebase themselves.
    /// </summary>
    public interface IFirebaseAppService
    {
        /// <summary>True once Firebase started; false when the SDK is not installed or its dependencies are missing on this device.</summary>
        Task<bool> WhenReady();
    }

    /// <inheritdoc />
    public sealed class FirebaseAppService : IFirebaseAppService
    {
        private readonly bool       log;
        private          Task<bool> ready;

        /// <param name="log">Log the start-up result (<see cref="FirebaseConfig.LogInitialization"/>).</param>
        public FirebaseAppService(bool log = true) { this.log = log; }

        public Task<bool> WhenReady() => this.ready ??= this.Start();

        private async Task<bool> Start()
        {
#if FIREBASE_APP_EXISTS
            try
            {
                var status = await global::Firebase.FirebaseApp.CheckAndFixDependenciesAsync();
                if (status != global::Firebase.DependencyStatus.Available)
                {
                    Debug.LogError($"[Firebase] Could not start: dependency status {status}.");
                    return false;
                }

                var app = global::Firebase.FirebaseApp.DefaultInstance;
                if (this.log) Debug.Log($"[Firebase] Started (project {app.Options.ProjectId}).");
                return true;
            }
            catch (global::Firebase.InitializationException e)
            {
                // Almost always the first-run case: the SDK is installed but the project's Firebase config file is not imported yet
                // (Firebase logs the missing file paths itself just before this).
                Debug.LogWarning($"[Firebase] Not started ({e.Message}). Import google-services.json (Android) and GoogleService-Info.plist (iOS) " +
                                 "in GDK Manager > Firebase. Firebase calls are skipped until then.");
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Firebase] Could not start: {e}");
                return false;
            }
#else
            await Task.CompletedTask;
            if (this.log) Debug.Log("[Firebase] SDK not installed (GDK Manager > Firebase), Firebase calls do nothing.");
            return false;
#endif
        }
    }
}
