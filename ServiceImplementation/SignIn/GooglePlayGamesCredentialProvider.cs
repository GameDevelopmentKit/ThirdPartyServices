namespace ServiceImplementation.SignIn
{
    using System;
    using Cysharp.Threading.Tasks;
    using GameFoundation.Scripts.Account;
    using GameFoundation.Scripts.Auth;
    using UnityEngine;

    /// <summary>
    /// Google Play Games sign-in for account linking (Android). Signs in to Play Games (silently, or with the Play Games sheet when
    /// that fails), then asks for a server auth code, which Unity Authentication exchanges for the player's Google Play identity.
    /// Needs: the Google Play Games plugin (GDK Manager &gt; Auth), the plugin's Android setup with the game's resources and the
    /// Web client id (Window &gt; Google Play Games &gt; Setup), and the Google Play Games identity provider in the Unity Cloud dashboard.
    /// </summary>
    public sealed class GooglePlayGamesCredentialProvider : IAuthCredentialProvider
    {
        private const float TimeoutSeconds = 60f;

        public AuthProvider Provider    => AuthProvider.GooglePlayGames;
        public string       DisplayName => "Google Play";

        public bool IsAvailable =>
#if GOOGLE_PLAY_GAMES_PLUGIN && UNITY_ANDROID && !UNITY_EDITOR
            true;
#else
            false;
#endif

        public async UniTask<AuthCredential> GetCredentialAsync()
        {
#if GOOGLE_PLAY_GAMES_PLUGIN && UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var platform = GooglePlayGames.PlayGamesPlatform.Activate();
                if (!platform.IsAuthenticated())
                {
                    // Silent sign-in first; when the player has not signed in to Play Games on this device, show its sign-in sheet.
                    var status = await SignIn(platform.Authenticate);
                    if (status != GooglePlayGames.BasicApi.SignInStatus.Success) status = await SignIn(platform.ManuallyAuthenticate);
                    if (status != GooglePlayGames.BasicApi.SignInStatus.Success)
                    {
                        Debug.LogWarning($"[Account] Google Play Games sign-in failed: {status}");
                        return null;
                    }
                }

                var code = new UniTaskCompletionSource<string>();
                platform.RequestServerSideAccess(true, authCode => code.TrySetResult(authCode));
                var (timedOut, authCode) = await code.Task.TimeoutWithoutException(TimeSpan.FromSeconds(TimeoutSeconds));
                if (timedOut || string.IsNullOrEmpty(authCode))
                {
                    // Usually the Web client id is missing from the plugin setup, or it does not match the Play Console.
                    Debug.LogWarning("[Account] Google Play Games returned no server auth code. Check the Web client id in the plugin setup.");
                    return null;
                }

                return AuthCredential.FromToken(this.Provider, authCode);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Account] Google Play Games sign-in failed: {e.Message}");
                return null;
            }
#else
            await UniTask.CompletedTask;
            return null;
#endif
        }

#if GOOGLE_PLAY_GAMES_PLUGIN && UNITY_ANDROID && !UNITY_EDITOR
        private static async UniTask<GooglePlayGames.BasicApi.SignInStatus> SignIn(Action<Action<GooglePlayGames.BasicApi.SignInStatus>> signIn)
        {
            var result = new UniTaskCompletionSource<GooglePlayGames.BasicApi.SignInStatus>();
            signIn(status => result.TrySetResult(status));
            var (timedOut, status) = await result.Task.TimeoutWithoutException(TimeSpan.FromSeconds(TimeoutSeconds));
            return timedOut ? GooglePlayGames.BasicApi.SignInStatus.Canceled : status;
        }
#endif
    }
}
