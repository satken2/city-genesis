// Disable outside standalone builds supported by Steamworks.NET, such as Web builds. Conditions match Steamworks.NET's files.
#if !(UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define DISABLESTEAMWORKS
#endif
using UnityEngine;
#if !DISABLESTEAMWORKS
using Steamworks;
#endif

/// <summary>
/// Singleton managing the SteamAPI lifecycle.
///
/// Unity はオーバーレイ・スクリーンショットと市長室のプレイヤー表示に Steam を使う。
/// 認証チケットの取得と検証依頼は親プロセスの Tauri が担当する。
///
/// The game continues even if initialization fails because Steam is not running,
/// the environment is outside Steam, or a DLL is missing.
///
/// Note: deliberately do not call SteamAPI.RestartAppIfNecessary.
/// Steam launches Tauri, the parent process. Calling it from Unity, the child process,
/// would restart through Steam, launching Tauri twice and disrupting the existing process tree.
/// Init works with the SteamAppId environment variable inherited from the parent,
/// or steam_appid.txt during development. The bundled standard SteamManager.cs
/// calls RestartAppIfNecessary, so this class replaces it.
/// </summary>
public class SteamService : MonoBehaviour
{
    public static SteamService Instance { get; private set; }

    /// <summary>Whether SteamAPI.Init succeeded.</summary>
    public bool Initialized { get; private set; }

    /// <summary>Current Steam user's display name (persona name), or null when Steam is unavailable.</summary>
    public string PersonaName
    {
        get
        {
#if !DISABLESTEAMWORKS
            if (!Initialized) return null;
            string name = SteamFriends.GetPersonaName();
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
#else
            return null;
#endif
        }
    }

    // 部屋を作り直しても同じ画像を使えるよう、テクスチャは SteamService が保持する。
    public Texture2D Avatar { get; private set; }
    public event System.Action AvatarLoaded;
    public event System.Action AchievementsChanged;

    public bool IsAchievementUnlocked(string apiName)
    {
#if !DISABLESTEAMWORKS
        return Initialized && SteamUserStats.GetAchievement(apiName, out bool unlocked) && unlocked;
#else
        return false;
#endif
    }

#if !DISABLESTEAMWORKS
    private Callback<AvatarImageLoaded_t> avatarCallback;
    private Callback<UserStatsReceived_t> statsReceivedCallback;
    private Callback<UserAchievementStored_t> achievementStoredCallback;

    private void LoadAvatar()
    {
        int image = SteamFriends.GetLargeFriendAvatar(SteamUser.GetSteamID());
        if (image == -1)
        {
            // ダウンロード中だけ完了通知を待ち、他のユーザーの通知は無視する。
            avatarCallback ??= Callback<AvatarImageLoaded_t>.Create(data =>
            {
                if (data.m_steamID == SteamUser.GetSteamID()) LoadAvatar();
            });
            return;
        }
        avatarCallback?.Dispose();
        avatarCallback = null;
        if (image <= 0 || !SteamUtils.GetImageSize(image, out uint width, out uint height)) return;
        var rgba = new byte[width * height * 4];
        if (!SteamUtils.GetImageRGBA(image, rgba, rgba.Length)) return;

        Avatar = new Texture2D((int)width, (int)height, TextureFormat.RGBA32, true)
        {
            name = "SteamAvatar",
            wrapMode = TextureWrapMode.Clamp,
        };
        Avatar.SetPixelData(rgba, 0);
        Avatar.Apply(true, true);
        AvatarLoaded?.Invoke();
    }
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

#if !DISABLESTEAMWORKS
        try
        {
            if (!Packsize.Test())
            {
                Debug.LogError("SteamService: Packsize テストに失敗しました。プラットフォームと Steamworks.NET のビルドが一致していません");
            }
            if (!DllCheck.Test())
            {
                Debug.LogError("SteamService: DllCheck テストに失敗しました。steam_api64.dll のバージョンが不正です");
            }

            Initialized = SteamAPI.Init();
            if (Initialized)
            {
                ulong gameId = new CGameID(SteamUtils.GetAppID()).m_GameID;
                statsReceivedCallback = Callback<UserStatsReceived_t>.Create(data =>
                {
                    if (data.m_nGameID == gameId && data.m_eResult == EResult.k_EResultOK &&
                        data.m_steamIDUser == SteamUser.GetSteamID())
                        AchievementsChanged?.Invoke();
                });
                achievementStoredCallback = Callback<UserAchievementStored_t>.Create(data =>
                {
                    if (data.m_nGameID == gameId && data.m_nCurProgress == 0 && data.m_nMaxProgress == 0)
                        AchievementsChanged?.Invoke();
                });
                LoadAvatar();
                Debug.Log($"SteamService: SteamAPI 初期化に成功しました (AppID: {SteamUtils.GetAppID().m_AppId})");
            }
            else
            {
                Debug.LogWarning(
                    "SteamService: SteamAPI.Init に失敗しました。Steam オーバーレイなしで続行します" +
                    "(Steam クライアント未起動、または SteamAppId/steam_appid.txt 未設定)");
            }
        }
        catch (System.DllNotFoundException e)
        {
            Debug.LogWarning($"SteamService: steam_api64.dll をロードできません。Steam オーバーレイなしで続行します: {e.Message}");
            Initialized = false;
        }
#else
        Debug.Log("SteamService: このプラットフォームでは Steamworks が無効です (DISABLESTEAMWORKS)");
#endif
    }

    private void Update()
    {
#if !DISABLESTEAMWORKS
        if (Initialized)
        {
            SteamAPI.RunCallbacks();
        }
#endif
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (Avatar != null) Destroy(Avatar);

#if !DISABLESTEAMWORKS
        if (Initialized)
        {
            avatarCallback?.Dispose();
            statsReceivedCallback?.Dispose();
            achievementStoredCallback?.Dispose();
            SteamAPI.Shutdown();
            Initialized = false;
        }
#endif
    }
}
