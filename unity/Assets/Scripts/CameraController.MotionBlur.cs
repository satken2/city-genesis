using UnityEngine;
using UnityEngine.Rendering;

public partial class CameraController
{
    private Volume motionBlurVolume;
    private Matrix4x4? previousViewProjection;

    private void OnEnable()
    {
        if (Instance != this) return;
        if (motionBlurVolume == null)
        {
            // ビルドでモーションブラーのシェーダーが除外されないよう、有効な設定をアセットに持つ。
            var profile = Resources.Load<VolumeProfile>("CameraMotionBlur");
            if (profile == null) return;
            var go = new GameObject("CameraMotionBlur");
            go.transform.SetParent(transform, false);
            motionBlurVolume = go.AddComponent<Volume>();
            motionBlurVolume.isGlobal = true;
            motionBlurVolume.sharedProfile = profile;
            motionBlurVolume.weight = 0f;
        }
        RenderPipelineManager.beginCameraRendering += UpdateMotionBlur;
    }

    private void DisableMotionBlur()
    {
        RenderPipelineManager.beginCameraRendering -= UpdateMotionBlur;
        if (motionBlurVolume != null) motionBlurVolume.weight = 0f;
        previousViewProjection = null;
    }

    private void UpdateMotionBlur(ScriptableRenderContext context, Camera renderingCamera)
    {
        // 同じレイヤーを使う別カメラや保存用の臨時描画には、街を見ていたときの動きを渡さない。
        motionBlurVolume.weight = 0f;
        if (renderingCamera != cam || CameraCaptureUtil.IsCapturing) return;
        if (!GraphicsConfig.MotionBlur || IsMenuBlurActive || InteriorMode.IsActive || VehicleRide.IsInCabin || AerialPhotoCapture.IsCapturing
            || (GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible))
        {
            previousViewProjection = null;
            return;
        }

        // 量は URP が画面上の移動量から決める。静止したフレームは全画面の処理自体を省く。
        var viewProjection = cam.nonJitteredProjectionMatrix * cam.worldToCameraMatrix;
        if (previousViewProjection.HasValue && !previousViewProjection.Value.Equals(viewProjection))
            motionBlurVolume.weight = 1f;
        previousViewProjection = viewProjection;
    }
}
