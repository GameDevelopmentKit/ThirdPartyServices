namespace Core.AnalyticServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.AnalyticServices.Data;
    using Core.AnalyticServices.Signal;
    using Newtonsoft.Json;
    using UnityEditor;
    using Zenject;

    /// <summary>
    /// Records the analytic events the game tracks in Play Mode (every <see cref="EventTrackedSignal"/> on the project container),
    /// for the GDK Manager's Analytics pages. Owned by the page editor: no static state, cleared when Play Mode ends.
    /// Events fired before the project container exists (the first frame) are not seen.
    /// </summary>
    public sealed class AnalyticsEventLog
    {
        public sealed class Entry
        {
            public DateTime     Time;
            public Type         Type;
            public string       Name;
            public string       Parameters;
            public List<string> Problems;
        }

        private const int MaxEntries = 200;

        private readonly List<Entry>          entries = new();
        private readonly Dictionary<Type, int> counts = new();
        private          SignalBus            signalBus;

        /// <summary>Raised after an event is recorded or the log is cleared (on the main thread).</summary>
        public event Action Changed;

        public IReadOnlyList<Entry> Entries     => this.entries;
        public bool                 IsListening => this.signalBus != null;

        public int CountOf(Type type) => this.counts.TryGetValue(type, out var count) ? count : 0;

        /// <summary>Starts listening once the project container exists; call it repeatedly (it does nothing when not needed).</summary>
        public void Update()
        {
            if (!EditorApplication.isPlaying)
            {
                if (this.signalBus != null || this.entries.Count > 0) this.Stop(true);
                return;
            }

            if (this.signalBus != null || !ProjectContext.HasInstance) return;
            var bus = ProjectContext.Instance.Container.TryResolve<SignalBus>();
            if (bus == null || !bus.IsSignalDeclared<EventTrackedSignal>()) return;

            this.Clear(); // a new Play session
            bus.Subscribe<EventTrackedSignal>(this.OnTracked);
            this.signalBus = bus;
        }

        public void Stop(bool clear)
        {
            try
            {
                this.signalBus?.TryUnsubscribe<EventTrackedSignal>(this.OnTracked);
            }
            catch (Exception)
            {
                // The container is already gone when Play Mode ends.
            }

            this.signalBus = null;
            if (clear) this.Clear();
        }

        public void Clear()
        {
            this.entries.Clear();
            this.counts.Clear();
            this.Changed?.Invoke();
        }

        private void OnTracked(EventTrackedSignal signal)
        {
            if (signal.TrackedEvent == null) return;
            var type = signal.TrackedEvent.GetType();
            var (name, data) = AnalyticsEventCatalog.ToFirebase(signal.TrackedEvent);
            data ??= new Dictionary<string, object>();

            var problems = AnalyticsEventCatalog.Check(name, data.Keys.ToList());
            problems.AddRange(data.Select(p => AnalyticsEventCatalog.CheckValue(p.Key, p.Value)).Where(p => p != null));

            string parameters;
            try
            {
                parameters = data.Count == 0 ? "" : JsonConvert.SerializeObject(data);
            }
            catch (Exception e)
            {
                parameters = $"<could not show: {e.Message}>";
            }

            this.entries.Insert(0, new Entry { Time = DateTime.Now, Type = type, Name = name, Parameters = parameters, Problems = problems });
            if (this.entries.Count > MaxEntries) this.entries.RemoveAt(this.entries.Count - 1);
            this.counts[type] = this.CountOf(type) + 1;
            this.Changed?.Invoke();
        }
    }
}
