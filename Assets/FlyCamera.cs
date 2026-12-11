using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class FlyCamera : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float moveSpeed = 3f;
    [SerializeField, Min(1f)] private float fastMultiplier = 3f;
    [SerializeField, Min(0.01f)] private float lookSensitivity = 0.1f;
    [SerializeField, Min(0.1f)] private float minimumSpeed = 0.5f;
    [SerializeField, Min(0.1f)] private float maximumSpeed = 30f;

    public float clearance;
    public float groundHeight;

    private bool isLooking;

  void LateUpdate() // Runs after character/target movement
    {
        Vector3 pos = transform.position;
        float minAllowedY = groundHeight + clearance;

        if (pos.y < minAllowedY)
        {
            pos.y = minAllowedY;
            transform.position = pos;
        }
    }
    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        if (keyboard == null || mouse == null)
            return;

        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        if (mouse.rightButton.wasPressedThisFrame && !overUI)
            SetLooking(true);
        else if (isLooking && !mouse.rightButton.isPressed)
            SetLooking(false);

        if (isLooking)
            Look(mouse.delta.ReadValue());

        float scroll = mouse.scroll.ReadValue().y;
        if (scroll != 0f && (isLooking || !overUI))
            moveSpeed = Mathf.Clamp(moveSpeed * (scroll > 0f ? 1.2f : 1f / 1.2f), minimumSpeed, maximumSpeed);

        Move(keyboard);
    }

    private void Look(Vector2 delta)
    {
        Vector3 angles = transform.eulerAngles;
        float pitch = Mathf.DeltaAngle(0f, angles.x);
        pitch = Mathf.Clamp(pitch - delta.y * lookSensitivity, -89f, 89f);
        float yaw = angles.y + delta.x * lookSensitivity;
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }

    private void Move(Keyboard keyboard)
    {
        Vector3 direction = Vector3.zero;
        if (keyboard.wKey.isPressed)
            direction += transform.forward;
        if (keyboard.sKey.isPressed)
            direction -= transform.forward;
        if (keyboard.dKey.isPressed)
            direction += transform.right;
        if (keyboard.aKey.isPressed)
            direction -= transform.right;
        if (keyboard.eKey.isPressed)
            direction += Vector3.up;
        if (keyboard.qKey.isPressed)
            direction -= Vector3.up;

        float speed = keyboard.shiftKey.isPressed ? moveSpeed * fastMultiplier : moveSpeed;
        transform.position += direction.normalized * (speed * Time.unscaledDeltaTime);
    }

    private void SetLooking(bool looking)
    {
        isLooking = looking;
        Cursor.lockState = looking ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !looking;
    }

    private void OnDisable()
    {
        if (isLooking)
            SetLooking(false);
    }
}
