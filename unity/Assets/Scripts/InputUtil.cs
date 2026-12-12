using UnityEngine;
using UnityEngine.InputSystem;

public static class InputUtil
{
    private static bool IsBlocked => !InteriorMode.IsMenuOverlayVisible && GameStateManager.Instance != null && !GameStateManager.Instance.IsWorldVisible;

    public const float ScrollNormalizationFactor = 1f / 120f;

    public static Vector3 MousePosition =>
        Mouse.current != null ? Mouse.current.position.ReadValue() : Vector3.zero;

    public static float ScrollY =>
        !IsBlocked && Mouse.current != null ? Mouse.current.scroll.ReadValue().y * ScrollNormalizationFactor : 0f;

    public static bool AnyKeyDown =>
        !IsBlocked && Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame;

    public static bool KeyPressed(Key key) =>
        !IsBlocked && Keyboard.current != null && Keyboard.current[key].isPressed;

    public static bool KeyWasPressedThisFrame(Key key) =>
        !IsBlocked && Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;

    // Esc for canceling edits/selections. The camera consumes it during fly/capture mode and on the exit frame, so do not pass it through.
    public static bool WorldEscapeWasPressed =>
        KeyWasPressedThisFrame(Key.Escape) && !(CameraController.Instance != null && CameraController.Instance.BlocksWorldInput);

    // Enter for pressing the open panel's confirm button. Alt+Enter is Unity's fullscreen toggle, so modified presses do not count.
    public static bool WorldEnterWasPressed =>
        (KeyWasPressedThisFrame(Key.Enter) || KeyWasPressedThisFrame(Key.NumpadEnter))
        && !KeyPressed(Key.LeftAlt) && !KeyPressed(Key.RightAlt) && !KeyPressed(Key.LeftCtrl) && !KeyPressed(Key.RightCtrl)
        && !KeyPressed(Key.LeftShift) && !KeyPressed(Key.RightShift);

    // Unmodified Enter for the startup title screen, read even while world input is blocked before the room finishes building.
    public static bool RawEnterWasPressed =>
        Keyboard.current != null
        && (Keyboard.current[Key.Enter].wasPressedThisFrame || Keyboard.current[Key.NumpadEnter].wasPressedThisFrame)
        && !Keyboard.current[Key.LeftAlt].isPressed && !Keyboard.current[Key.RightAlt].isPressed
        && !Keyboard.current[Key.LeftCtrl].isPressed && !Keyboard.current[Key.RightCtrl].isPressed
        && !Keyboard.current[Key.LeftShift].isPressed && !Keyboard.current[Key.RightShift].isPressed;

    public static bool LeftMouseWasPressedThisFrame =>
        !IsBlocked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;

    public static bool RightMouseWasPressedThisFrame =>
        !IsBlocked && Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;

    public static bool LeftMouseIsPressed =>
        !IsBlocked && Mouse.current != null && Mouse.current.leftButton.isPressed;

    public static bool LeftMouseWasReleasedThisFrame =>
        !IsBlocked && Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame;

    public static bool RightMouseIsPressed =>
        !IsBlocked && Mouse.current != null && Mouse.current.rightButton.isPressed;

    public static bool RightMouseWasReleasedThisFrame =>
        !IsBlocked && Mouse.current != null && Mouse.current.rightButton.wasReleasedThisFrame;

    public static bool MiddleMouseWasPressedThisFrame =>
        !IsBlocked && Mouse.current != null && Mouse.current.middleButton.wasPressedThisFrame;

    public static bool MiddleMouseIsPressed =>
        !IsBlocked && Mouse.current != null && Mouse.current.middleButton.isPressed;

    public static bool MiddleMouseWasReleasedThisFrame =>
        !IsBlocked && Mouse.current != null && Mouse.current.middleButton.wasReleasedThisFrame;
}
