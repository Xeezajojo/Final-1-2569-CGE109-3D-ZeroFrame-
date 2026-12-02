using UnityEngine;
using UnityEngine.InputSystem;

namespace RisingKit
{
    /// <summary>
    /// All bindings are defined in code (keyboard/mouse + gamepad), so no .inputactions asset is needed.
    /// Change the binding strings in Build() to remap.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class RisingInput : MonoBehaviour
    {
        public bool lockCursor = true;

        InputAction move, lookMouse, lookStick, jump, light, heavy, blade, ninja, dodge, lockOn;
        InputAction switchLeft, switchRight, scroll;
        InputAction[] all;

        public Vector2 Move => move.ReadValue<Vector2>();
        /// <summary>Mouse delta in pixels for this frame.</summary>
        public Vector2 LookMouse => lookMouse.ReadValue<Vector2>();
        /// <summary>Right stick, -1..1.</summary>
        public Vector2 LookStick => lookStick.ReadValue<Vector2>();

        public bool JumpPressed => jump.WasPressedThisFrame();
        public bool JumpReleased => jump.WasReleasedThisFrame();
        public bool LightPressed => light.WasPressedThisFrame();
        public bool HeavyPressed => heavy.WasPressedThisFrame();
        public bool BladePressed => blade.WasPressedThisFrame();
        public bool BladeHeld => blade.IsPressed();
        public bool NinjaHeld => ninja.IsPressed();
        public bool DodgePressed => dodge.WasPressedThisFrame();
        public bool LockOnPressed => lockOn.WasPressedThisFrame();
        public bool SwitchLeftPressed => switchLeft.WasPressedThisFrame();
        public bool SwitchRightPressed => switchRight.WasPressedThisFrame();
        /// <summary>Mouse wheel (sign only is meaningful).</summary>
        public float Scroll => scroll.ReadValue<float>();

        void Awake() => Build();

        void Build()
        {
            move = new InputAction("Move", InputActionType.Value);
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            move.AddBinding("<Gamepad>/leftStick");

            lookMouse = new InputAction("LookMouse", InputActionType.Value, "<Mouse>/delta");
            lookStick = new InputAction("LookStick", InputActionType.Value, "<Gamepad>/rightStick");

            jump = Button("Jump", "<Keyboard>/space", "<Gamepad>/buttonSouth");
            light = Button("Light", "<Mouse>/leftButton", "<Gamepad>/buttonWest");
            heavy = Button("Heavy", "<Mouse>/rightButton", "<Gamepad>/buttonNorth");
            blade = Button("Blade", "<Keyboard>/q", "<Gamepad>/leftTrigger");
            ninja = Button("NinjaRun", "<Keyboard>/leftShift", "<Gamepad>/rightShoulder");
            dodge = Button("Dodge", "<Keyboard>/leftCtrl", "<Gamepad>/buttonEast");
            lockOn = Button("LockOn", "<Keyboard>/tab", "<Gamepad>/leftShoulder");

            switchLeft = Button("SwitchTargetLeft", "<Keyboard>/leftArrow", "<Gamepad>/dpad/left");
            switchRight = Button("SwitchTargetRight", "<Keyboard>/rightArrow", "<Gamepad>/dpad/right");
            scroll = new InputAction("Scroll", InputActionType.Value, "<Mouse>/scroll/y");

            all = new[] { move, lookMouse, lookStick, jump, light, heavy, blade, ninja, dodge, lockOn, switchLeft, switchRight, scroll };
        }

        static InputAction Button(string name, string keyboardOrMouse, string gamepad)
        {
            var a = new InputAction(name, InputActionType.Button);
            a.AddBinding(keyboardOrMouse);
            a.AddBinding(gamepad);
            return a;
        }

        void OnEnable()
        {
            if (all == null) Build();
            foreach (var a in all) a.Enable();
        }

        void OnDisable()
        {
            if (all == null) return;
            foreach (var a in all) a.Disable();
        }

        void OnDestroy()
        {
            if (all == null) return;
            foreach (var a in all) a.Dispose();
            all = null;
        }

        void Start()
        {
            if (lockCursor) SetCursor(true);
        }

        void Update()
        {
            if (!lockCursor) return;
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) SetCursor(false);
            else if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
                SetCursor(true);
        }

        public static bool CursorLocked => Cursor.lockState == CursorLockMode.Locked;

        static void SetCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
