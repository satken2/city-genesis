using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AOT;
using UnityEngine;

/// <summary>
/// Utilities for Unity-window operations: bringing it to the foreground and moving it to an adjacent display.
///
/// When the UI (Tauri) sends world:change_state over IPC,
/// Unity cannot process mouse events if its window is in the background.
/// Call this utility when entering editing states (STATE_EDIT_*)
/// to bring the window forward and allow intuitive map interaction.
///
/// Windows SetForegroundWindow can fail when the calling process is not in the foreground.
/// Call AllowSetForegroundWindow(ASFW_ANY) first to mitigate this restriction.
/// On macOS the UI is non-activating panels that can hold keyboard focus while Unity stays active,
/// so bringing Unity forward means making its window key again (through the Objective-C runtime, no native plugin).
/// In Web builds, the 3D view is a page canvas, so bringing it forward means focusing that canvas.
/// </summary>
public static class WindowUtil
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void GenesisWeb_FocusCanvas();
#elif UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
    private const string OBJC = "/usr/lib/libobjc.A.dylib";

    [DllImport(OBJC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(OBJC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIntPtr(IntPtr receiver, IntPtr selector);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void SendBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void SendIntPtrArg(IntPtr receiver, IntPtr selector, IntPtr value);
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint dwThreadId, EnumWindowsProc lpfn, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>
    /// Constant allowing all processes to call SetForegroundWindow.
    /// </summary>
    private const uint ASFW_ANY = unchecked((uint)-1);
    private const uint GW_OWNER = 4;
    private static IntPtr cachedHwnd;
    private static IntPtr enumFoundHwnd;

    [MonoPInvokeCallback(typeof(EnumWindowsProc))]
    private static bool CollectTopLevelWindow(IntPtr hWnd, IntPtr lParam)
    {
        if (!IsWindowVisible(hWnd) || GetWindow(hWnd, GW_OWNER) != IntPtr.Zero) return true;
        enumFoundHwnd = hWnd;
        return false;
    }

    // Tauri にフォーカスがある間は GetActiveWindow() が IntPtr.Zero を返すため、
    // 記憶した HWND か自スレッドの可視トップレベルウィンドウから Unity のウィンドウを特定する。
    private static IntPtr FindUnityWindow()
    {
        IntPtr active = GetActiveWindow();
        if (active != IntPtr.Zero)
        {
            cachedHwnd = active;
            return active;
        }
        if (cachedHwnd != IntPtr.Zero && IsWindow(cachedHwnd) && IsWindowVisible(cachedHwnd))
        {
            return cachedHwnd;
        }
        enumFoundHwnd = IntPtr.Zero;
        EnumThreadWindows(GetCurrentThreadId(), CollectTopLevelWindow, IntPtr.Zero);
        if (enumFoundHwnd != IntPtr.Zero) cachedHwnd = enumFoundHwnd;
        return enumFoundHwnd;
    }
#endif

    /// <summary>
    /// Bring the current Unity window to the OS foreground.
    ///
    /// Call AllowSetForegroundWindow(ASFW_ANY) first
    /// to ease Windows SetForegroundWindow restrictions.
    /// Works in both the Editor and standalone builds.
    /// </summary>
    public static void BringToForeground()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        GenesisWeb_FocusCanvas();
#elif UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
        IntPtr app = SendIntPtr(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
        SendBool(app, sel_registerName("activateIgnoringOtherApps:"), true);
        IntPtr window = SendIntPtr(app, sel_registerName("mainWindow"));
        if (window == IntPtr.Zero)
        {
            Debug.LogWarning("[WindowUtil] NSApp.mainWindow is nil; skipping bringing Unity forward.");
            return;
        }
        SendIntPtrArg(window, sel_registerName("makeKeyAndOrderFront:"), IntPtr.Zero);
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        AllowSetForegroundWindow(ASFW_ANY);

        IntPtr hWnd = FindUnityWindow();
        if (hWnd == IntPtr.Zero)
        {
            Debug.LogWarning("[WindowUtil] Unity ウィンドウを特定できなかったため前面化をスキップします。");
            return;
        }

        bool result = SetForegroundWindow(hWnd);
        if (!result)
        {
            Debug.LogWarning("[WindowUtil] SetForegroundWindow が失敗しました。ウィンドウが既に前面か、OS制約により拒否された可能性があります。");
        }
#endif
    }

    /// <summary>
    /// Move Unity to an adjacent display: next when direction is positive, otherwise previous.
    ///
    /// Display enumeration order is not guaranteed to match Tauri's, so the UI sends only a direction;
    /// Unity chooses the neighbor using its own Screen.GetDisplayLayout enumeration.
    /// Do not save the destination here. Unity records UnitySelectMonitor on exit and restores it at next launch.
    /// Do nothing in the Editor, where the game view belongs to the Editor window.
    /// </summary>
    public static void MoveToAdjacentDisplay(int direction)
    {
        if (Application.isEditor)
        {
            Debug.Log("[WindowUtil] エディタ実行中のため、ディスプレイの移動をスキップします。");
            return;
        }

        var displays = new List<DisplayInfo>();
        Screen.GetDisplayLayout(displays);
        int count = displays.Count;
        if (count <= 1) return;

        DisplayInfo current = Screen.mainWindowDisplayInfo;
        int index = Math.Max(0, displays.FindIndex(d => d.Equals(current)));
        DisplayInfo target = displays[direction > 0 ? (index + 1) % count : (index + count - 1) % count];

        // Fullscreen windows align to the destination display's top-left corner, so use the origin.
        AsyncOperation move = Screen.MoveMainWindowTo(target, Vector2Int.zero);
        move.completed += _ =>
        {
            // Render at the destination display's native resolution, as on startup, rather than retaining the previous display's resolution.
            if (Screen.fullScreenMode != FullScreenMode.Windowed
                && (Screen.width != target.width || Screen.height != target.height))
            {
                Screen.SetResolution(target.width, target.height, Screen.fullScreenMode);
            }
        };
    }
}
