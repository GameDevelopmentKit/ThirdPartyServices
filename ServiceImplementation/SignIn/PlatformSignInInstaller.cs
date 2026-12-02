namespace ServiceImplementation.SignIn
{
    using GameFoundation.Scripts.Account;
    using Zenject;

    /// <summary>
    /// Adds the platform sign-in providers to the account popup, in one call after <c>CloudSaveInstaller</c>:
    /// <code>PlatformSignInInstaller.Install(this.Container);</code>
    /// Google Play Games shows on Android builds and Game Center on iOS builds, each only when its plugin is installed
    /// (GDK Manager &gt; Auth &gt; Sign-in providers). The Email provider is bound by <c>CloudSaveInstaller</c> itself.
    /// </summary>
    public class PlatformSignInInstaller : Installer<PlatformSignInInstaller>
    {
        public override void InstallBindings()
        {
            this.Container.Bind<IAuthCredentialProvider>().To<GooglePlayGamesCredentialProvider>().AsSingle();
            this.Container.Bind<IAuthCredentialProvider>().To<GameCenterCredentialProvider>().AsSingle();
        }
    }
}
