using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Parameters for entering an interior view via `interior:enter`.
/// 市長室と世帯訪問の共通要求。世帯の調達実績は入室時に Unity が取得する。
/// </summary>
public sealed class InteriorEnterRequest
{
    public string Kind;
    public int? BuildingId;
    public GeneratedModels.AgentData Household;
    public string Variant;
    public string Floor;
    public string[] KeepWindowTypes;
    public Dictionary<string, string> Labels = new Dictionary<string, string>();
    public Dictionary<string, object> Payload = new Dictionary<string, object>();

    public string GetPayloadString(string key, string fallback = "")
    {
        if (Payload != null && Payload.TryGetValue(key, out object value) && value != null)
            return value.ToString();
        return fallback;
    }

    public bool GetPayloadBool(string key, bool fallback = false)
    {
        if (Payload == null || !Payload.TryGetValue(key, out object value) || value == null)
            return fallback;
        if (value is bool b) return b;
        return bool.TryParse(value.ToString(), out bool parsed) ? parsed : fallback;
    }

    public string GetLabel(string key, string fallback = "")
    {
        if (Labels != null && Labels.TryGetValue(key, out string value) && !string.IsNullOrEmpty(value))
            return value;
        return fallback;
    }
}

/// <summary>
/// Incremental visual update while staying inside an interior (`interior:update`),
/// such as refreshing the city nameplate texture without rebuilding the room.
/// </summary>
public sealed class InteriorUpdateRequest
{
    public Dictionary<string, string> Labels = new Dictionary<string, string>();
    public Dictionary<string, object> Payload = new Dictionary<string, object>();

    public string GetString(string key, string fallback = null)
    {
        if (Payload != null && Payload.TryGetValue(key, out object value) && value != null)
            return value.ToString();
        return fallback;
    }

    public bool GetBool(string key, bool fallback = false)
    {
        if (Payload == null || !Payload.TryGetValue(key, out object value) || value == null)
            return fallback;
        if (value is bool b) return b;
        return bool.TryParse(value.ToString(), out bool parsed) ? parsed : fallback;
    }
}

/// <summary>
/// Camera framing and look-around constraints returned by a room builder in room-local space.
/// Room-local +Z faces the front window / road; +Y is up.
/// </summary>
public struct InteriorViewConfig
{
    public Vector3 RoomSize;
    public float? AmbientIntensity;
    public Vector3 EyeLocal;
    public Vector3 LookAtLocal;
    public float MaxYawDelta;
    public float MinPitch;
    public float MaxPitch;
    public float FieldOfView;
    public float NearClipPlane;
    public bool HasWindow;
    public Vector3 WindowCenterLocal;
    public Pose? ExitSeatLocal;
    /// <summary>視点が動ける範囲。部屋ローカルの XZ の長方形を重ねた和で、空なら部屋のメッシュから求める。</summary>
    public Rect[] MoveAreas;
    /// <summary>
    /// 窓の位置が決まった建物で面を消す範囲の左右(部屋ローカルの X)と奥(Z)。高さは床から RoomSize.y まで、窓より外側は無制限。
    /// </summary>
    public Vector2 OpeningX;
    public float OpeningBackZ;
    public string DefaultExitTransition;
    public bool CurtainStartsClosed;
    public bool OpenCurtainOnReveal;
    public bool AutoExitAfterCurtain;
    public bool ReturnToSavedCameraOnExit;
    public bool AllowEscapeExit;
}

/// <summary>
/// Builder contract for a specific interior room kind (mayor_office, household).
/// </summary>
public interface IInteriorRoomBuilder
{
    void Build(
        Transform root,
        InteriorEnterRequest request,
        InteriorPlacementResult placement,
        List<InteriorHotspot> hotspots,
        out InteriorViewConfig viewConfig);

    bool TrySeamlessTransition(
        Transform root,
        InteriorEnterRequest request,
        InteriorPlacementResult placement,
        List<InteriorHotspot> hotspots,
        MonoBehaviour coroutineHost,
        Action<GameObject> onSubtreeAdded,
        out InteriorViewConfig viewConfig);

    void UpdateRoom(InteriorUpdateRequest update);

    void SetCurtainOpen(float open01);

    void Dispose();
}
