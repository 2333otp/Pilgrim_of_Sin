using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace PilgrimOfSin
{
    /// <summary>按鍵圖示要用哪一套。</summary>
    public enum GlyphDevice { PlayStation, Xbox, Switch, KeyboardMouse }

    /// <summary>
    /// 追蹤玩家「最後實際操作」的是哪種裝置（PS / Xbox / Switch 手把，或鍵盤滑鼠），
    /// 給所有按鍵圖示（引導、操作說明、提示列）決定要顯示哪一套圖。
    ///
    /// · 任何裝置按下按鍵、推動搖桿、移動滑鼠 → 切到該裝置。
    /// · 剛進遊戲還沒操作時：有接手把就先顯示手把（沿用原本「優先顯示手把」的規則），沒有就顯示鍵鼠。
    /// · 認不出的手把一律當 PS（遊戲原本就是照 PS 手把設計的）。
    /// </summary>
    public static class InputDeviceStyle
    {
        private static GlyphDevice _current;
        private static bool _inited;
        private static System.IDisposable _anyButton;

        // 滑鼠一幀移動超過這麼多像素才算「在用滑鼠」，避免桌面上輕碰就切走
        private const float MouseMovePixels = 12f;
        private const float StickThreshold = 0.5f;

        public static GlyphDevice Current
        {
            get { EnsureInit(); return _current; }
        }

        public static bool IsGamepad => Current != GlyphDevice.KeyboardMouse;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _anyButton?.Dispose();
            _anyButton = null;
            InputSystem.onDeviceChange -= OnDeviceChange;
            InputSystem.onAfterUpdate -= OnAfterUpdate;
            _inited = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void EnsureInit()
        {
            if (_inited || !Application.isPlaying) return;
            _inited = true;

            _current = Gamepad.current != null ? Classify(Gamepad.current) : GlyphDevice.KeyboardMouse;
            _anyButton = InputSystem.onAnyButtonPress.Call(c => Use(c.device));
            InputSystem.onDeviceChange += OnDeviceChange;
            InputSystem.onAfterUpdate += OnAfterUpdate;
        }

        private static void Use(InputDevice device)
        {
            if (device is Keyboard || device is Mouse || device is Gamepad)
                _current = Classify(device);
        }

        // 搖桿、滑鼠移動不算「按鍵」，onAnyButtonPress 抓不到，每次輸入更新後補看一下
        private static void OnAfterUpdate()
        {
            var mouse = Mouse.current;
            if (mouse != null && _current != GlyphDevice.KeyboardMouse &&
                mouse.delta.ReadValue().sqrMagnitude > MouseMovePixels * MouseMovePixels)
            {
                _current = GlyphDevice.KeyboardMouse;
                return;
            }

            var pads = Gamepad.all;
            for (int i = 0; i < pads.Count; i++)
            {
                var g = pads[i];
                if (g.leftStick.ReadValue().magnitude > StickThreshold || g.rightStick.ReadValue().magnitude > StickThreshold)
                {
                    _current = Classify(g);
                    return;
                }
            }
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (!(device is Gamepad)) return;
            switch (change)
            {
                case InputDeviceChange.Added:
                case InputDeviceChange.Reconnected:
                    _current = Classify(device); // 剛插上手把，大多是要拿來玩
                    break;
                case InputDeviceChange.Removed:
                case InputDeviceChange.Disconnected:
                    if (_current == GlyphDevice.KeyboardMouse) break;
                    var rest = Gamepad.all;
                    GlyphDevice next = GlyphDevice.KeyboardMouse;
                    for (int i = 0; i < rest.Count; i++)
                        if (rest[i] != device) { next = Classify(rest[i]); break; }
                    _current = next;
                    break;
            }
        }

        public static GlyphDevice Classify(InputDevice device)
        {
            if (device is Keyboard || device is Mouse) return GlyphDevice.KeyboardMouse;

            string layout = device.layout;
            if (BasedOn(layout, "DualShockGamepad")) return GlyphDevice.PlayStation;      // DS4、DualSense
            if (BasedOn(layout, "XInputController")) return GlyphDevice.Xbox;            // Xbox 與大部分 PC 手把
            if (BasedOn(layout, "SwitchProControllerHID")) return GlyphDevice.Switch;

            string name = ((device.description.product ?? "") + " " + (device.description.manufacturer ?? "")).ToLowerInvariant();
            if (name.Contains("xbox")) return GlyphDevice.Xbox;
            if (name.Contains("nintendo") || name.Contains("pro controller") || name.Contains("joy-con")) return GlyphDevice.Switch;
            return GlyphDevice.PlayStation;
        }

        private static bool BasedOn(string layout, string baseLayout)
            => !string.IsNullOrEmpty(layout) && InputSystem.IsFirstLayoutBasedOnSecond(layout, baseLayout);
    }
}
