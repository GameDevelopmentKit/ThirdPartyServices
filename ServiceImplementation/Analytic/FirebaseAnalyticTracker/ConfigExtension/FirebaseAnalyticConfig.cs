namespace Core.AnalyticServices
{
    using Sirenix.OdinInspector;
    using UnityEngine;

    /// <summary>
    /// Firebase part of the Analytic config. It compiles into 3rdCore.Analytic through the .asmref next to it, so it must not sit behind
    /// FIREBASE_SDK_EXISTS: that symbol is defined only in the FirebaseTracker assembly, so the field would be missing while the tracker reads it.
    /// </summary>
    public partial class AnalyticConfig
    {
        // Prevent events that do not conform to Firebase conventions from being fired
        [BoxGroup("Firebase")]
        [InfoBox("When enabled, Firebase Analytics will enforce strict naming conventions for events and parameters. This helps ensure data integrity and consistency in your analytics reports. " +
                 "If an event or parameter name does not conform to Firebase's naming rules, it will be rejected and not logged.", InfoMessageType.Warning)]
        [Tooltip("Drop events and parameters whose names break Firebase's naming rules instead of sending them.")]
        public bool firebaseStrictMode = true;
    }
}
