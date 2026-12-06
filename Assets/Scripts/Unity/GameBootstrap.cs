using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Boots the game even if the opened scene is empty: creates the
    /// GameManager + HUD root after the first scene loads.</summary>
    public static class GameBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Object.FindFirstObjectByType<GameManager>() != null) return;
            var go = new GameObject("Game");
            go.AddComponent<GameManager>();
            go.AddComponent<HUD>();
        }
    }
}
