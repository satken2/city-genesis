using TMPro;
using UnityEngine;

/// <summary>
/// Caption at the top of the screen showing the controls of camera modes that hide Tauri's UI (fly, walk, capture, drive). Blank while the UI is visible.
/// Keep each caption to one English line: the panel is sized for one line and the font supports only Latin text.
/// </summary>
public class ModeTextDisplay : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI modeText;

    public void ShowFlyMode() => Show("Fly | WASD/RF: move | Right-drag: look | Esc: exit");

    public void ShowWalkMode(bool choosing) => Show(choosing
        ? "Walk | Click: start here | Esc: cancel" : "Walk | WASD: move | Shift: run | Right-drag: look | Esc: exit");

    public void ShowCinematicMode(bool orbit, bool paused, bool hasPivot)
    {
        string head = orbit ? (hasPivot ? "Orbit" : "Orbit: no target") : "Travel";
        string space = orbit && !hasPivot ? "retry" : paused ? "play" : "pause";
        Show($"{head} | Space: {space} | Shift: {(orbit ? "travel" : "orbit")} | Esc: exit");
    }

    /// <summary>Text is built by <see cref="VehicleRide.RideCaption"/>.</summary>
    public void ShowRideMode(string caption) => Show(caption);

    public void Clear() => Show("");

    private void Show(string text)
    {
        if (modeText != null) modeText.text = text;
    }
}
