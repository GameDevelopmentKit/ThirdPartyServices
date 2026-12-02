namespace ServiceImplementation.FirebaseAnalyticTracker
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Core.AnalyticServices;
    using Core.AnalyticServices.CommonEvents;
    using Core.AnalyticServices.Data;
    using Newtonsoft.Json;
    using ServiceImplementation.FirebaseServices;
    using UnityEngine;
    using Zenject;

    public class FirebaseAnalyticTracker : BaseTracker
    {
        private readonly   AnalyticsEventCustomizationConfig customizationConfig;
        private readonly   IFirebaseAppService               firebaseApp;
        protected override TaskCompletionSource<bool>        TrackerReady         { get; } = new TaskCompletionSource<bool>();
        protected override Dictionary<Type, EventDelegate>   CustomEventDelegates { get; }

        /// <param name="firebaseApp">Shared Firebase start-up (bound by <see cref="FirebaseInstaller"/>); a private one is used when it is not bound.</param>
        public FirebaseAnalyticTracker(SignalBus signalBus, AnalyticConfig analyticConfig, AnalyticsEventCustomizationConfig customizationConfig,
            [InjectOptional] IFirebaseAppService firebaseApp = null) : base(signalBus, analyticConfig)
        {
            this.customizationConfig = customizationConfig;
            this.firebaseApp         = firebaseApp ?? new FirebaseAppService();
            this.CustomEventDelegates = new Dictionary<Type, EventDelegate>
            {
                { typeof(AdsRevenueEvent), this.TrackAdsRevenue }
            };
        }

        protected override HashSet<Type>              IgnoreEvents    => this.customizationConfig.IgnoreEvents;
        protected override HashSet<string>            IncludeEvents   => this.customizationConfig.IncludeEvents;
        protected override Dictionary<string, string> CustomEventKeys => this.customizationConfig.CustomEventKeys;

        protected override async Task TrackerSetup()
        {
            if (this.TrackerReady.Task.IsCompleted) return;

            // The base constructor calls this before this class's constructor body ran; wait one tick so firebaseApp is set.
            await Task.Yield();
            var started = await this.firebaseApp.WhenReady();

#if FIREBASE_SDK_EXISTS
            // Firebase is installed but could not start (e.g. no google-services file): drop events instead of calling into a broken SDK.
            // The ready task still completes normally; cancelling it would throw in every event already waiting on it.
            this.unavailable = !started;
#endif
            // Without the SDK the FirebaseAnalytics placeholder swallows the calls, so events can flow (and show in debug logs).
            this.TrackerReady.TrySetResult(started);
            if (!this.unavailable && this.pendingUserId != null) FirebaseAnalytics.SetUserId(this.pendingUserId);
            this.pendingUserId = null;
        }

        /// <summary>Set when Firebase could not start: every call is skipped.</summary>
        private bool unavailable;

        /// <summary>A user id set before Firebase started, applied once it did.</summary>
        private string pendingUserId;

        private bool CanSend => this.TrackerReady.Task.IsCompleted && !this.unavailable;

        private void TrackAdsRevenue(IEvent trackedEvent, Dictionary<string, object> data)
        {
            if (!this.CanSend) return;
            if (trackedEvent is not AdsRevenueEvent adRevenue)
            {
                Debug.LogError("trackedEvent in AdsRevenue is not of correct type");

                return;
            }

            var parameters = new Dictionary<string, object>
            {
                ["ad_platform"]  = adRevenue.AdsRevenueSourceId,
                ["ad_source"]    = adRevenue.AdNetwork,
                ["ad_unit_name"] = adRevenue.AdUnit,
                ["ad_format"]    = adRevenue.AdFormat,
                ["placement"]    = adRevenue.Placement,
                ["value"]        = adRevenue.Revenue,
                ["currency"]     = string.IsNullOrEmpty(adRevenue.Currency) ? "USD" : adRevenue.Currency
            };
            
            FirebaseAnalytics.LogEvent("ad_impression", parameters);
        }

        protected override void SetUserId(string userId)
        {
            // The user id signal does not wait for the tracker to be ready: keep it until Firebase started.
            if (!this.TrackerReady.Task.IsCompleted) this.pendingUserId = userId;
            else if (!this.unavailable) FirebaseAnalytics.SetUserId(userId);
        }

        protected override void OnChangedProps(Dictionary<string, object> changedProps)
        {
            if (this.CanSend) FirebaseAnalytics.SetUserProperty(changedProps);
        }

        protected override void OnEvent(string name, Dictionary<string, object> data)
        {
            if (!this.CanSend) return;
            if (!name.IsNameValid(out var error))
            {
                Debug.LogError($"Firebase: Event name error: {name} {error}");

#if FIREBASE_SDK_EXISTS
                if (this.analyticConfig.firebaseStrictMode) return;
#endif
            }

            if (data == null)
            {
                FirebaseAnalytics.LogEvent(name);
                if (this.analyticConfig.debugMode) Debug.Log($"Firebase: OnEvent - {name}");

                return;
            }

#if FIREBASE_SDK_EXISTS
            if (!this.CheckConventions(data))
            {
                if (this.analyticConfig.firebaseStrictMode) return;
            }
#endif

            if (this.analyticConfig.debugMode) Debug.Log($"Firebase: OnEvent - {name} - {JsonConvert.SerializeObject(data)}");
            switch (data.Count)
            {
                case > 1:
                    FirebaseAnalytics.LogEvent(name, data);

                    break;
                case 1:
                    var (key, value) = data.First();

                    switch (value)
                    {
                        case long longValue:
                            FirebaseAnalytics.LogEvent(name, key, longValue);

                            break;
                        case int intValue:
                            FirebaseAnalytics.LogEvent(name, key, intValue);

                            break;
                        case string stringValue:
                            FirebaseAnalytics.LogEvent(name, key, stringValue);

                            break;
                        case double doubleValue:
                            FirebaseAnalytics.LogEvent(name, key, doubleValue);

                            break;
                        case float floatValue:
                            FirebaseAnalytics.LogEvent(name, key, floatValue);

                            break;
                        default:
                            FirebaseAnalytics.LogEvent(name, key, JsonConvert.SerializeObject(value));

                            break;
                    }

                    break;
                default:
                    FirebaseAnalytics.LogEvent(name);

                    break;
            }
        }

        private bool CheckConventions(Dictionary<string, object> data)
        {
            foreach (KeyValuePair<string, object> entry in data)
            {
                if (!entry.Key.IsNameValid(out var error))
                {
                    Debug.LogError($"Parameter name error: {entry.Key} {error}");

                    return false;
                }

                if (!entry.Value.IsParameterValueValid(out error))
                {
                    Debug.LogError($"Parameter {entry.Key} value error: {entry.Value} {error}");

                    return false;
                }
            }

            return true;
        }
    }
}
// #endif
