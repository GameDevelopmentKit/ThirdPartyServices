namespace ServiceImplementation.FireBaseRemoteConfig
{
    using GameConfigs;
    using ServiceImplementation.FirebaseServices;
    using Zenject;

    /// <summary>
    /// Everything a game needs for remote config in one call, for the project installer:
    /// <code>RemoteConfigServicesInstaller.Install(this.Container);</code>
    /// Binds the provider picked by the installed packages (Firebase when Firebase Remote Config is installed, a stand-in that
    /// returns the defaults otherwise), the shared Firebase start-up, the fetch signal and <see cref="RemoteConfigLoader"/>.
    /// Then call <c>await remoteConfigLoader.FetchAsync()</c> in the loading screen.
    /// </summary>
    public class RemoteConfigServicesInstaller : Installer<RemoteConfigServicesInstaller>
    {
        public override void InstallBindings()
        {
            FirebaseInstaller.Install(this.Container);
            RemoteConfigInstaller.Install(this.Container);
            this.Container.DeclareSignal<RemoteConfigFetchedSucceededSignal>().OptionalSubscriber();

            // Settings from the GDK Manager "Remote Config" tab; null (defaults) until the tab has created them.
            this.Container.Bind<RemoteConfigFetchConfig>()
                .FromMethod(ctx =>
                {
                    var gdkConfig = ctx.Container.TryResolve<GDKConfig>();
                    return gdkConfig != null && gdkConfig.HasGameConfig<RemoteConfigFetchConfig>() ? gdkConfig.GetGameConfig<RemoteConfigFetchConfig>() : null;
                })
                .AsCached();
            this.Container.Bind<RemoteConfigLoader>().AsSingle();
        }
    }
}
