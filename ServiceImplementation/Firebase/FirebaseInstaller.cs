namespace ServiceImplementation.FirebaseServices
{
    using GameConfigs;
    using Zenject;

    /// <summary>
    /// Binds <see cref="FirebaseConfig"/> (from the GDK config) and the shared <see cref="IFirebaseAppService"/>.
    /// The product installers (analytics, remote config) call it themselves; installing it more than once binds it once.
    /// </summary>
    public class FirebaseInstaller : Installer<FirebaseInstaller>
    {
        public override void InstallBindings()
        {
            if (this.Container.HasBinding<IFirebaseAppService>()) return;

            this.Container.Bind<FirebaseConfig>().FromResolveGetter<GDKConfig>(config => config.GetGameConfig<FirebaseConfig>()).AsCached();
            this.Container.Bind<IFirebaseAppService>()
                .FromMethod(ctx =>
                {
                    var config = ctx.Container.Resolve<FirebaseConfig>();
                    return new FirebaseAppService(config == null || config.LogInitialization);
                })
                .AsSingle();
        }
    }
}
