#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
#define INTERIOR_NEW_INPUT
using UnityEngine.InputSystem;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(CharacterController))]
public sealed class TavernWalk : MonoBehaviour
{
    [SerializeField] private Transform eye;
    [SerializeField, Min(0f)] private float speed = 2.35f;
    [SerializeField, Min(0f)] private float sensitivity = 2.15f;
    [SerializeField] private string menuScene = "GoblinHideout";
    private CharacterController body;
    private Vector3 startPoint;
    private float yaw, pitch, startYaw, startPitch;

    private void Start()
    {
        body = GetComponent<CharacterController>();
        startPoint = transform.position;
        startYaw = yaw = transform.eulerAngles.y;
        startPitch = pitch = Mathf.DeltaAngle(0, eye.localEulerAngles.x);
        Capture(true);
    }

    private static void Capture(bool on)
    {
        Cursor.lockState = on ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !on;
    }

    private void OnDisable() => Capture(false);

    private static bool Pressed(KeyCode key)
    {
#if INTERIOR_NEW_INPUT
        var kb = Keyboard.current;
        if (kb == null) return false;
        switch (key)
        {
            case KeyCode.Tab: return kb.tabKey.wasPressedThisFrame;
            case KeyCode.R: return kb.rKey.wasPressedThisFrame;
            case KeyCode.Escape: return kb.escapeKey.wasPressedThisFrame;
            case KeyCode.W: return kb.wKey.isPressed;
            case KeyCode.A: return kb.aKey.isPressed;
            case KeyCode.S: return kb.sKey.isPressed;
            case KeyCode.D: return kb.dKey.isPressed;
            default: return false;
        }
#else
        if (key == KeyCode.Tab || key == KeyCode.R || key == KeyCode.Escape)
            return Input.GetKeyDown(key);
        return Input.GetKey(key);
#endif
    }

    private void Update()
    {
        if (Pressed(KeyCode.Tab) && !string.IsNullOrEmpty(menuScene)
            && Application.CanStreamedLevelBeLoaded(menuScene))
        {
            Capture(false);
            SceneManager.LoadScene(menuScene);
            return;
        }
        if (Pressed(KeyCode.Escape)) { Capture(false); return; }
        if (Pressed(KeyCode.R))
        {
            body.enabled = false;
            transform.SetPositionAndRotation(startPoint, Quaternion.Euler(0, yaw = startYaw, 0));
            eye.localRotation = Quaternion.Euler(pitch = startPitch, 0, 0);
            body.enabled = true;
            return;
        }
        if (Cursor.lockState != CursorLockMode.Locked)
        {
#if INTERIOR_NEW_INPUT
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) Capture(true);
#else
            if (Input.GetMouseButtonDown(0)) Capture(true);
#endif
            return;
        }
#if INTERIOR_NEW_INPUT
        Vector2 delta = Mouse.current != null ? Mouse.current.delta.ReadValue() * .1f : Vector2.zero;
#else
        Vector2 delta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
#endif
        yaw += delta.x * sensitivity;
        pitch = Mathf.Clamp(pitch - delta.y * sensitivity, -83f, 83f);
        transform.rotation = Quaternion.Euler(0, yaw, 0);
        eye.localRotation = Quaternion.Euler(pitch, 0, 0);
        float x = (Pressed(KeyCode.D) ? 1f : 0f) - (Pressed(KeyCode.A) ? 1f : 0f);
        float z = (Pressed(KeyCode.W) ? 1f : 0f) - (Pressed(KeyCode.S) ? 1f : 0f);
        var direction = Vector3.ClampMagnitude(transform.right * x + transform.forward * z, 1f);
        body.Move((direction * speed + Vector3.down * 2f) * Mathf.Min(Time.deltaTime, .05f));
    }
}
