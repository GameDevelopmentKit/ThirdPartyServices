namespace ServiceImplementation.FireBaseRemoteConfig
{
    using System;
    using System.Collections.Generic;
    using GameConfigs;
    using UnityEngine;

    /// <summary>
    /// Settings of the GDK Manager "Remote Config" tab: how long start-up waits for the fetch, and the keys the game reads.
    /// Used by <see cref="RemoteConfigLoader"/>. The provider itself (Firebase) is installed from the "Firebase > Setup" page.
    /// </summary>
    public class RemoteConfigFetchConfig : ScriptableObject, IGameConfig
    {
        [Tooltip("Seconds start-up waits for the remote config fetch before it continues with the values the game has (BackpackAdventures uses 5).")]
        [SerializeField] private float fetchTimeoutSeconds = 5f;

        [Tooltip("Wait for the fetch on the very first launch too. Off: the first launch fetches in the background and the values are used " +
                 "from the next launch, so a new player never waits on the network.")]
        [SerializeField] private bool waitOnFirstLaunch;

        [Tooltip("The keys the game reads, with the value used when the key is missing or the fetch failed. " +
                 "Keeps the list in one place for the team; in Play Mode the tab shows each key's fetched value.")]
        [SerializeField] private List<RemoteConfigKeyInfo> keys = new();

        public float                              FetchTimeoutSeconds => Mathf.Max(0f, this.fetchTimeoutSeconds);
        public bool                               WaitOnFirstLaunch   => this.waitOnFirstLaunch;
        public IReadOnlyList<RemoteConfigKeyInfo> Keys                => this.keys;
    }

    /// <summary>One remote config key the game reads.</summary>
    [Serializable]
    public class RemoteConfigKeyInfo
    {
        [Tooltip("Key name, exactly as in the Firebase console.")]
        public string key;

        [Tooltip("Value used when the key is missing or the fetch failed.")]
        public string defaultValue;

        [Tooltip("What the key controls and who reads it.")]
        public string note;
    }
}
