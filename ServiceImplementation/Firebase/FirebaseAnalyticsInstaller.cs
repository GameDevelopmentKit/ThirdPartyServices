namespace ServiceImplementation.FirebaseServices
{
    using Core.AnalyticServices;
    using Core.AnalyticServices.CommonEvents;
    using Core.AnalyticServices.Data;
    using Zenject;

    /// <summary>
    /// Everything a game needs for Firebase Analytics in one call, for the project installer:
    /// <code>FirebaseAnalyticsInstaller.Install(this.Container);</code>
    /// Installs the shared Firebase start-up, the analytic service with its trackers, and starts tracking once the container is built.
    /// The SDK itself is installed from GDK Manager > Firebase; until then every call is a no-op, so the line can go in before the SDK.
    /// </summary>
    public class FirebaseAnalyticsInstaller : Installer<FirebaseAnalyticsInstaller>
    {
        public override void InstallBindings()
        {
            FirebaseInstaller.Install(this.Container);
            AnalyticServicesInstaller.Install(this.Container);
            this.Container.BindInterfacesTo<AnalyticsStarter>().AsSingle();
        }
    }

    /// <summary>
    /// Starts the analytic service. Firebase already measures sessions and engagement itself, so the analytic module's own
    /// heartbeat (every 30 s) and focus events are not forwarded: they would only cost event quota.
    /// </summary>
    public sealed class AnalyticsStarter : IInitializable
    {
        /// <summary>Events never sent to Firebase. Constant data, also read by the GDK Manager's event list.</summary>
        public static readonly System.Type[] IgnoredEvents = { typeof(Heartbeat), typeof(FocusIn), typeof(FocusOut) };

        private readonly IAnalyticServices                 analyticServices;
        private readonly AnalyticsEventCustomizationConfig customization;

        public AnalyticsStarter(IAnalyticServices analyticServices, AnalyticsEventCustomizationConfig customization)
        {
            this.analyticServices = analyticServices;
            this.customization    = customization;
        }

        public void Initialize()
        {
            foreach (var type in IgnoredEvents) this.customization.IgnoreEvents.Add(type);
            this.analyticServices.Start();
        }
    }
}
