using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Simple on-foot movement and third-person mouse-look for the lodge interior.
/// Requires a CharacterController on the same GameObject and a camera Transform.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerWalkController : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField, Min(0f)] private float walkSpeed = 3f;
    [SerializeField, Min(0f)] private float sprintSpeed = 6f;
    [SerializeField, Min(0f)] private float rotationSmoothTime = 0.08f;

    [Header("Animation")]
    [SerializeField] private Animator animator;
    [SerializeField] private string movementSpeedParameter = "Speed";
    [SerializeField, Min(0f)] private float animationDampTime = 0.1f;

    [Header("Camera")]
    [SerializeField] private Transform playerCamera;
    [SerializeField] private Vector3 cameraOffset = new Vector3(0f, 1.6f, -3.5f);
    [SerializeField, Min(0f)] private float mouseSensitivity = 0.12f;
    [SerializeField] private float minPitch = -35f;
    [SerializeField] private float maxPitch = 65f;
    [SerializeField, Min(0.01f)] private float cameraCollisionRadius = 0.2f;
    [SerializeField, Min(0f)] private float cameraCollisionPadding = 0.1f;
    [SerializeField, Min(0f)] private float cameraReturnSmoothTime = 0.15f;

    private CharacterController characterController;
    private float yaw;
    private float pitch;
    private float turnSmoothVelocity;
    private float currentCameraDistance;
    private float cameraDistanceSmoothVelocity;
    private int movementSpeedParameterHash;
    private bool controlsEnabled = true;
    private Transform cinematicCameraShot;

    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
        if (animator == null)
            animator = GetComponentInChildren<Animator>();
        movementSpeedParameterHash = Animator.StringToHash(movementSpeedParameter);

        if (playerCamera == null && Camera.main != null)
            playerCamera = Camera.main.transform;

        if(gameObject.scene.name==PauseMenu.Lodge)
        {
            characterController.enabled=false;
            transform.SetPositionAndRotation(new Vector3(-30.98f,-13.23f,-899.08f),Quaternion.Euler(0,128,0));
            characterController.skinWidth=.025f;
            characterController.enabled=true;
            transform.Find("PlayerModel").localPosition+=Vector3.up*.045f;
            cameraOffset=new Vector3(0,.115f,-2.46f);
            pitch=7;
            yaw=128;
            playerCamera.GetComponent<Camera>().nearClipPlane=.05f;
            currentCameraDistance=2.46f;
            return;
        }
        yaw = transform.eulerAngles.y;
        if (playerCamera != null)
            pitch = playerCamera.eulerAngles.x;

        currentCameraDistance = new Vector2(cameraOffset.x, cameraOffset.z).magnitude;
    }

    private void OnEnable()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private void OnDisable()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Update()
    {
        if (!controlsEnabled || PauseMenu.IsPaused || PauseMenu.Arriving)
            return;

        ReadLookInput();
        MovePlayer();
    }

    private void LateUpdate()
    {
        if (!PauseMenu.IsPaused) UpdateCameraPosition();
    }

    private void ReadLookInput()
    {
        if (Mouse.current == null)
            return;

        Vector2 mouseDelta = Mouse.current.delta.ReadValue() * PauseMenu.MouseScale;
        yaw += mouseDelta.x * mouseSensitivity;
        pitch -= mouseDelta.y * mouseSensitivity;
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
    }

    private void MovePlayer()
    {
        if (Keyboard.current == null)
        {
            characterController.SimpleMove(Vector3.zero);
            UpdateMovementAnimation(0f);
            return;
        }

        Vector2 input = Vector2.zero;
        if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) input.y += 1f;
        if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) input.y -= 1f;
        if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) input.x += 1f;
        if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) input.x -= 1f;
        input = Vector2.ClampMagnitude(input, 1f);

        Vector3 moveDirection = Quaternion.Euler(0f, yaw, 0f) * new Vector3(input.x, 0f, input.y);
        if (input.sqrMagnitude > 0.001f)
        {
            float targetAngle = Mathf.Atan2(moveDirection.x, moveDirection.z) * Mathf.Rad2Deg;
            float smoothedAngle = Mathf.SmoothDampAngle(
                transform.eulerAngles.y,
                targetAngle,
                ref turnSmoothVelocity,
                rotationSmoothTime);
            transform.rotation = Quaternion.Euler(0f, smoothedAngle, 0f);
        }

        bool sprinting = Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed;
        float speed = sprinting ? sprintSpeed : walkSpeed;
        characterController.SimpleMove(moveDirection * speed);
        UpdateMovementAnimation(input.magnitude * speed);
    }

    private void UpdateMovementAnimation(float movementSpeed)
    {
        if (animator != null)
            animator.SetFloat(movementSpeedParameterHash, movementSpeed, animationDampTime, Time.deltaTime);
    }

    private void UpdateCameraPosition()
    {
        if (playerCamera == null)
            return;

        if (cinematicCameraShot != null)
        {
            playerCamera.SetPositionAndRotation(cinematicCameraShot.position, cinematicCameraShot.rotation);
            return;
        }

        Quaternion cameraRotation = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 lookTarget = transform.position + Vector3.up * cameraOffset.y;
        Vector3 horizontalOffset = new Vector3(cameraOffset.x, 0f, cameraOffset.z);
        float desiredDistance = horizontalOffset.magnitude;
        Vector3 cameraDirection = cameraRotation * horizontalOffset.normalized;
        float safeDistance = GetSafeCameraDistance(lookTarget, cameraDirection, desiredDistance);

        // Move in quickly when something blocks the view, then ease back out.
        if (safeDistance < currentCameraDistance)
            currentCameraDistance = safeDistance;
        else
            currentCameraDistance = Mathf.SmoothDamp(
                currentCameraDistance,
                safeDistance,
                ref cameraDistanceSmoothVelocity,
                cameraReturnSmoothTime);

        playerCamera.position = lookTarget + cameraDirection * currentCameraDistance;
        playerCamera.rotation = cameraRotation;
    }

    public void BeginInteraction(Transform cameraShot)
    {
        controlsEnabled = false;
        cinematicCameraShot = cameraShot;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public void EndInteraction()
    {
        cinematicCameraShot = null;
        controlsEnabled = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private float GetSafeCameraDistance(Vector3 origin, Vector3 direction, float desiredDistance)
    {
        RaycastHit[] hits = Physics.SphereCastAll(
            origin,
            cameraCollisionRadius,
            direction,
            desiredDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float safeDistance = desiredDistance;
        foreach (RaycastHit hit in hits)
        {
            if (hit.collider.transform == transform || hit.collider.transform.IsChildOf(transform))
                continue;

            safeDistance = Mathf.Min(safeDistance, Mathf.Max(0f, hit.distance - cameraCollisionPadding));
        }

        return safeDistance;
    }
}
