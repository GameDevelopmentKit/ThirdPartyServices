// Dùng khi không có bản nào khác: bản mobile cần FIREBASE_SDK_EXISTS, bản web chỉ có trong build WebGL (FirebaseWebGL.asmdef loại Editor ra)
#if !(FIREBASE_SDK_EXISTS && !UNITY_WEBGL) && !(FIREBASE_WEBGL && UNITY_WEBGL && !UNITY_EDITOR)

namespace ServiceImplementation.FirebaseAnalyticTracker
{
    using System.Collections.Generic;
    using Core.AnalyticServices.CommonEvents;

    /// <summary>
    /// Placeholder in case Firebase SDK is not available or current platform is not WebGL
    /// </summary>
    public class FirebaseAnalytics
    {
        public static void SetUserId(string userId)                                 { }
        public static void SetUserProperty(Dictionary<string, object> changedProps) { }
        public static void LogEvent(string name)                                    { }
        public static void LogEvent(string name, Dictionary<string, object> data)   { }
        public static void LogEvent(string name, string data, long longValue)       { }
        public static void LogEvent(string name, string data, string stringValue)   { }
        public static void LogEvent(string name, string data, double doubleValue)   { }
        public static void LogEventPurchase(IapTransactionDidSucceed data)          { }
        public static void SetAnalyticsCollectionEnabled(bool b)                    { }
    }
}

#endif