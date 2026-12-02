namespace ServiceImplementation.SignIn
{
    using System;
    using Cysharp.Threading.Tasks;
    using GameFoundation.Scripts.Account;
    using GameFoundation.Scripts.Auth;
    using UnityEngine;

    /// <summary>
    /// Apple Game Center sign-in for account linking (iOS). Authenticates the local Game Center player, then fetches the identity
    /// verification signature, which Unity Authentication checks with Apple.
    /// Needs: Apple's Core and GameKit plugins (GDK Manager &gt; Auth), the Game Center capability on the app in App Store Connect and
    /// Xcode, and the Apple Game Center identity provider (with the bundle id) in the Unity Cloud dashboard.
    /// </summary>
    public sealed class GameCenterCredentialProvider : IAuthCredentialProvider
    {
        public AuthProvider Provider    => AuthProvider.AppleGameCenter;
        public string       DisplayName => "Game Center";

        public bool IsAvailable =>
#if APPLE_GAMEKIT_PLUGIN && UNITY_IOS && !UNITY_EDITOR
            true;
#else
            false;
#endif

        public async UniTask<AuthCredential> GetCredentialAsync()
        {
#if APPLE_GAMEKIT_PLUGIN && UNITY_IOS && !UNITY_EDITOR
            try
            {
                var player = Apple.GameKit.GKLocalPlayer.Local;
                if (!player.IsAuthenticated) player = await Apple.GameKit.GKLocalPlayer.Authenticate();
                if (player == null || !player.IsAuthenticated)
                {
                    Debug.LogWarning("[Account] Game Center sign-in failed or was cancelled.");
                    return null;
                }

                var items     = await player.FetchItems();
                var signature = items?.GetSignature();
                var salt      = items?.GetSalt();
                if (signature == null || signature.Length == 0 || salt == null || salt.Length == 0 ||
                    string.IsNullOrEmpty(items.PublicKeyUrl) || string.IsNullOrEmpty(player.TeamPlayerId))
                {
                    Debug.LogWarning("[Account] Game Center returned incomplete identity verification data.");
                    return null;
                }

                return AuthCredential.FromAppleGameCenter(Convert.ToBase64String(signature), player.TeamPlayerId, items.PublicKeyUrl,
                    Convert.ToBase64String(salt), items.Timestamp);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Account] Game Center sign-in failed: {e.Message}");
                return null;
            }
#else
            await UniTask.CompletedTask;
            return null;
#endif
        }
    }
}
