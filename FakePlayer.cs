using System.Collections;
using System.Collections.Generic;
using InControl;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Test driver for the player through a virtual gamepad: buttons and the left stick are fed to InControl as a
    /// real pad's would be, so the player moves, jumps and attacks by the game's own input handling (buffering,
    /// held buttons, charge, talisman styles) instead of states set from code.
    /// Uses the game's default pad bindings (PlayerGamePlayActionSet / PlayerBaseActionSet).
    /// </summary>
    internal static class FakePlayer
    {
        internal enum Button { Jump, Attack, Foo, Dodge, Parry, Heal, Arrow }

        private static readonly Dictionary<Button, InputControlType> Map = new Dictionary<Button, InputControlType>
        {
            { Button.Jump, InputControlType.Action1 },
            { Button.Attack, InputControlType.Action3 },
            { Button.Foo, InputControlType.RightBumper },
            { Button.Dodge, InputControlType.RightTrigger },
            { Button.Parry, InputControlType.LeftBumper },
            { Button.Heal, InputControlType.DPadUp },
            { Button.Arrow, InputControlType.Action4 },
        };

        private class VirtualPad : InputDevice
        {
            internal readonly HashSet<InputControlType> Down = new HashSet<InputControlType>();
            internal float StickX;
            internal float StickY;

            internal VirtualPad() : base("Test Pad")
            {
                foreach (var t in Map.Values)
                {
                    AddControl(t, t.ToString());
                }
                AddControl(InputControlType.LeftStickLeft, "Left Stick Left");
                AddControl(InputControlType.LeftStickRight, "Left Stick Right");
                AddControl(InputControlType.LeftStickUp, "Left Stick Up");
                AddControl(InputControlType.LeftStickDown, "Left Stick Down");
            }

            public override void Update(ulong updateTick, float deltaTime)
            {
                foreach (var t in Map.Values)
                {
                    UpdateWithState(t, Down.Contains(t), updateTick, deltaTime);
                }
                UpdateWithValue(InputControlType.LeftStickLeft, Mathf.Max(0f, -StickX), updateTick, deltaTime);
                UpdateWithValue(InputControlType.LeftStickRight, Mathf.Max(0f, StickX), updateTick, deltaTime);
                UpdateWithValue(InputControlType.LeftStickDown, Mathf.Max(0f, -StickY), updateTick, deltaTime);
                UpdateWithValue(InputControlType.LeftStickUp, Mathf.Max(0f, StickY), updateTick, deltaTime);
            }
        }

        /// <summary>
        /// PlayerInputBinder.OnApplicationFocus switches all input off when the window loses focus (the user
        /// switching to another window mid test): kept on every frame while the pad is plugged in.
        /// </summary>
        private class KeepInput : MonoBehaviour
        {
            private void Update()
            {
                InputManager.Enabled = true;
            }
        }

        private static VirtualPad pad;
        private static KeepInput keep;
        private static InputDevice oldDevice;
        private static bool oldSuspend;

        internal static bool Active => pad != null;

        /// <summary>Plugs the pad in and makes it the device the player's actions read.</summary>
        internal static void Attach()
        {
            if (pad != null || Player.i == null)
            {
                return;
            }
            // Taken before the pad is plugged in: the game may switch to a newly attached device by itself
            var input = Player.i.playerInput;
            oldDevice = input.gameplayActions.Device;
            // InControl stops reading devices while the game window is not in front (the test runs while the
            // user works in other windows): kept reading for the pad
            oldSuspend = InputManager.SuspendInBackground;
            InputManager.SuspendInBackground = false;
            pad = new VirtualPad();
            InputManager.AttachDevice(pad);
            input.SetDevice(pad);
            keep = Plugin.Instance.gameObject.AddComponent<KeepInput>();
            Plugin.Log.LogInfo($"[FakePlayer] pad attached (was {(oldDevice != null ? oldDevice.Name : "none")}, suspend in background was {oldSuspend}, focused={Application.isFocused})");
        }

        /// <summary>Lets go of everything and gives the player's actions back to the device they had.</summary>
        internal static void Detach()
        {
            if (pad == null)
            {
                return;
            }
            ReleaseAll();
            if (Player.i != null)
            {
                Player.i.playerInput.SetDevice(oldDevice);
            }
            InputManager.DetachDevice(pad);
            InputManager.SuspendInBackground = oldSuspend;
            if (keep != null)
            {
                Object.Destroy(keep);
                keep = null;
            }
            InputManager.Enabled = Application.isFocused;
            pad = null;
            Plugin.Log.LogInfo("[FakePlayer] pad detached");
        }

        /// <summary>Every button and the stick let go.</summary>
        internal static void ReleaseAll()
        {
            if (pad != null)
            {
                pad.Down.Clear();
                pad.StickX = pad.StickY = 0f;
            }
        }

        internal static void Set(Button b, bool down)
        {
            if (pad == null)
            {
                return;
            }
            if (down)
            {
                pad.Down.Add(Map[b]);
            }
            else
            {
                pad.Down.Remove(Map[b]);
            }
        }

        internal static bool IsDown(Button b) => pad != null && pad.Down.Contains(Map[b]);

        /// <summary>The left stick: x -1 left .. 1 right, y -1 down .. 1 up.</summary>
        internal static void Stick(float x, float y = 0f)
        {
            if (pad != null)
            {
                pad.StickX = Mathf.Clamp(x, -1f, 1f);
                pad.StickY = Mathf.Clamp(y, -1f, 1f);
            }
        }

        /// <summary>Holds a button for this long (a tap is about two frames), then lets go.</summary>
        internal static IEnumerator Press(Button b, float seconds = 0.05f)
        {
            Set(b, true);
            float t0 = Time.time;
            do
            {
                yield return null;
            }
            while (Time.time - t0 < seconds);
            Set(b, false);
            yield return null;
        }
    }
}
