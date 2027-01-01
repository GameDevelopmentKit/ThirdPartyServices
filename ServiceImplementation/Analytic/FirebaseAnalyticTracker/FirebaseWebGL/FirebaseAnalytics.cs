#if FIREBASE_WEBGL
namespace ServiceImplementation.FirebaseAnalyticTracker
{
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using Newtonsoft.Json;
    using Core.AnalyticServices.CommonEvents;
    
    public class FirebaseAnalytics
    {
        public static void SetUserId(string userId) => AnalyticsSetUserIdWeb(userId);

        public static void SetUserProperty(string name, string property) => AnalyticsSetUserPropertyWeb1(name, property);
        
        public static void SetUserProperty(Dictionary<string, object> properties) => AnalyticsSetUserPropertyWeb2(JsonConvert.SerializeObject((object)properties));

        public static void LogEvent(string name) => AnalyticsLogEventWeb3(name);

        public static void LogEvent(string name, string param, string value) => AnalyticsLogEventWeb1(name, param, value);

        public static void LogEvent(string name, string param, int value) => LogNumber(name, param, value);

        public static void LogEvent(string name, string param, double value) => LogNumber(name, param, value);

        public static void LogEvent(string name, string param, float value) => LogNumber(name, param, value);

        public static void LogEvent(string name, string param, long value) => LogNumber(name, param, value);
        
        public static void LogEvent(string name, Dictionary<string, object> parameters) => AnalyticsLogEventWeb2(name, JsonConvert.SerializeObject((object)parameters));

        public static void LogEventPurchase(IapTransactionDidSucceed data){}

        // Gửi dạng số, gửi dạng chữ thì Google Analytics không tính trung bình được
        private static void LogNumber(string name, string param, object value) => LogEvent(name, new Dictionary<string, object> { { param, value } });

        // Trên web Firebase tự bật khi trang nạp xong. Muốn tắt thì AllowFireEvents = false, FirebaseAnalyticTracker sẽ không gọi vào đây nữa
        public static void SetAnalyticsCollectionEnabled(bool b) { }
        
        [DllImport("__Internal")]
        private static extern void AnalyticsSetUserIdWeb(string id);

        [DllImport("__Internal")]
        private static extern void AnalyticsSetUserPropertyWeb1(string prop, string value);
        
        [DllImport("__Internal")]
        private static extern void AnalyticsSetUserPropertyWeb2(string properties);

        [DllImport("__Internal")]
        private static extern void AnalyticsLogEventWeb1(string name, string param, string value);

 		[DllImport("__Internal")]
        private static extern void AnalyticsLogEventWeb2(string name, string parameters);
        
        [DllImport("__Internal")]
        private static extern void AnalyticsLogEventWeb3(string name);
    }
}
#endif