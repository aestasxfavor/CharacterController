using UnityEngine;

/// <summary>
/// 마우스 입력을 기반으로 CameraRig의 좌우(yaw), 상하(pitch) 회전을 처리하는 컨트롤러
/// 거리, 어깨 오프셋, 롤, FOV 같은 연출 값은 ParkourCameraDirector가 담당함
/// 롤이 없는 CameraRig를 PlayerController에 이동 방향 기준으로 넘겨서
/// 카메라 롤이 걸려도 입력 방향이 틀어지지 않게 함
/// </summary>
public class CameraController : MonoBehaviour
{
    // 마우스 yaw/pitch가 적용되는 카메라 리그 (플레이어와 독립된 오브젝트)
    [SerializeField] private Transform cameraRig;

    // 마우스 Look 입력을 가져오기 위한 입력 처리 컴포넌트
    [SerializeField] private InputHandler inputHandler;

    [SerializeField] private float mouseSensitivity = 0.08f;
    [SerializeField] private float minPitch = -25f;
    [SerializeField] private float maxPitch = 60f;
    [SerializeField] private bool useMouseLook = true;

    [Header("Yaw 자동 정렬 (마우스 입력이 없을 때 카메라가 이동 방향을 따라감)")]
    [Tooltip("끄면 기존처럼 마우스로만 yaw가 바뀜 (A/B 비교용)")]
    [SerializeField] private bool autoAlignEnabled = true;

    [Tooltip("마우스 입력이 끊긴 뒤 자동 정렬을 다시 시작하기까지 기다리는 시간(초)")]
    [SerializeField, Min(0f)] private float resumeDelay = 1.2f;

    [Tooltip("벽 달리기 중 마우스 입력이 끊긴 뒤 정렬을 다시 시작하기까지 기다리는 시간(초). 벽 달리기는 짧아서 일반 대기보다 훨씬 짧게 둔다")]
    [SerializeField, Min(0f)] private float wallRunResumeDelay = 0.3f;

    [Tooltip("벽 달리기 중 정렬 세기가 0에서 1까지 올라가는 시간(초)")]
    [SerializeField, Min(0.01f)] private float wallRunRampTime = 0.15f;

    [Tooltip("이 값 이상의 Look 입력이면 마우스를 움직이는 것으로 본다 (마우스 떨림 무시용)")]
    [SerializeField, Min(0f)] private float lookInputThreshold = 0.05f;

    [Tooltip("카메라 yaw와 이동 방향의 차이가 이 각도(도) 이상이면 정렬을 시작한다")]
    [SerializeField, Range(0f, 90f)] private float startAngle = 6f;

    [Tooltip("정렬 중 차이가 이 각도(도) 이하가 되면 정렬을 멈춘다 (시작 각도보다 작아야 함)")]
    [SerializeField, Range(0f, 45f)] private float stopAngle = 1.5f;

    [Tooltip("따라가는 세기(1/초). 클수록 빨리 따라감. 20도 차이에서 값 2이면 처음에 초당 약 40도")]
    [SerializeField, Min(0f)] private float followGain = 2f;

    [Tooltip("따라가는 최대 속도(도/초)")]
    [SerializeField, Min(0f)] private float maxFollowSpeed = 120f;

    [Tooltip("정렬이 막 시작되거나 풀릴 때 세기가 0에서 1까지 올라가는 시간(초). 갑자기 도는 느낌을 줄임")]
    [SerializeField, Min(0.01f)] private float rampTime = 0.35f;

    [Tooltip("이 속도(m/s) 미만으로 움직이면 이동 방향이 없는 것으로 보고 정렬하지 않음")]
    [SerializeField, Min(0f)] private float minMoveSpeed = 2f;

    [Tooltip("이동 방향 계산용 속도 평활 시간(초). 작으면 민감하고 크면 둔함")]
    [SerializeField, Min(0.01f)] private float moveDirSmoothTime = 0.1f;

    [Tooltip("이동 방향이 카메라 정면에서 이 각도(도) 이상 벗어나면 카메라를 향해 오는 이동으로 보고 정렬하지 않음")]
    [SerializeField, Range(90f, 180f)] private float towardCameraAngle = 120f;

    [Tooltip("공중에서 따라가는 세기 배율. 공중 조향과 싸우지 않게 지상보다 약하게 시작")]
    [SerializeField, Min(0f)] private float airMultiplier = 0.5f;

    [Tooltip("벽 달리기 중 따라가는 세기 배율. 벽 달리기 중에는 더 빠르게 정렬")]
    [SerializeField, Min(0f)] private float wallRunMultiplier = 3f;

    [Tooltip("로그: 정렬 상태를 콘솔에 찍음 (평소에는 끔)")]
    [SerializeField] private bool logAutoAlign = false;

    private float yaw;
    private float pitch;

    // 자동 정렬 상태
    private PlayerController playerController;
    private Vector3 lastPlayerPosition;
    private bool hasLastPosition;
    private Vector3 smoothedVelocity;
    private float timeSinceLook = 999f;
    private float alignWeight;
    private bool isAligning;
    private float alignError;
    private float nextAlignLogTime;

    [Header("커서")]
    public bool lockCursor = true;
    public KeyCode unlockKey = KeyCode.Escape;

    public Transform CameraRig => cameraRig;
    public float Yaw => yaw;
    public float Pitch => pitch;

    // 진단용 읽기 전용 값 (ParkourCameraDirector 로그에서 사용)
    public float AlignWeight => alignWeight;
    public bool IsAutoAligning => isAligning && alignWeight > 0.001f;
    public float AlignError => alignError;

    private void Reset()
    {
        FindReferences();
    }

    private void OnValidate()
    {
        // 정지 각도가 시작 각도보다 크면 정렬이 시작하자마자 멈춰 버림
        if (stopAngle > startAngle) stopAngle = startAngle;
    }

    private void Awake()
    {
        FindReferences();
    }

    private void Start()
    {
        if (cameraRig == null)
        {
            Debug.LogWarning("cameraRig를 찾지 못함");
            return;
        }

        InitCameraRotation();

        playerController = GetComponent<PlayerController>();

        if (playerController != null)
        {
            // MovementController에서 카메라 기준 이동 방향을 계산할 수 있도록
            // 롤이 없는 CameraRig Transform 전달함
            playerController.SetCameraTransform(cameraRig);
        }

        //if(lockCursor)
        //{
        //    SetCursor(true);
        //}
    }

    // 입력 누적은 Update에서 처리함
    // 카메라 위치 갱신(ParkourCameraDirector.LateUpdate)보다 항상 먼저 실행되도록 하기 위함
    private void Update()
    {
        // 커서
        // NewInputSystem으로 변경예정
        //if (lockCursor)
        //{
        //    if (Input.GetKeyDown(unlockKey)) SetCursor(false);
        //    else if (Input.GetMouseButtonDown(0) && Cursor.lockState != CursorLockMode.Locked) SetCursor(true);
        //}

        //bool canControl = !lockCursor || Cursor.lockState == CursorLockMode.Locked;

        if (!useMouseLook) return;
        if (inputHandler == null || cameraRig == null) return;

        Vector2 lookInput = inputHandler.Look;

        // 마우스 입력을 누적하여 좌우 yaw와 상하 pitch 값 계산
        yaw += lookInput.x * mouseSensitivity;
        pitch -= lookInput.y * mouseSensitivity;

        // 상하 회전은 지정한 각도 범위 안에서 제한
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

        // 마우스 입력이 없으면 yaw를 이동 방향으로 따라가게 함 (마우스 yaw는 위에서 이미 즉시 반영됨)
        UpdateAutoAlign(lookInput, Time.deltaTime);

        // 리그는 yaw와 pitch만 가짐 (롤은 항상 0)
        cameraRig.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }

    /// <summary>
    /// yaw 자동 정렬
    /// 규칙
    ///  - 이동 중이고 마우스 입력이 없으면 yaw가 실제 이동 방향(위치 변화로 계산)으로 따라간다
    ///  - 마우스 입력이 들어오면 즉시 멈추고, 입력이 끊긴 뒤 resumeDelay가 지나면 세기를 서서히 올리며 다시 시작
    ///  - 카메라를 향해 오는 이동(S 입력, 또는 이동 방향이 towardCameraAngle 이상 벗어남)에서는 회전하지 않음
    ///  - 벽 달리기는 배율을 올려 빠르게, 공중은 약하게, Slide / Vault / Mantle / Rolling 중에는 멈추고 끝난 뒤 정렬
    /// 입력 방향의 기준이 되는 CameraRig의 yaw만 바꾸므로 롤과는 무관함
    /// </summary>
    private void UpdateAutoAlign(Vector2 lookInput, float deltaTime)
    {
        if (deltaTime <= 0.0001f) return;

        UpdateMoveVelocity(deltaTime);

        // 1) 마우스 입력: 들어오면 즉시 정렬을 멈추고 대기 시간을 다시 센다
        bool mouseActive = lookInput.sqrMagnitude >= lookInputThreshold * lookInputThreshold;

        if (mouseActive)
        {
            timeSinceLook = 0f;
            alignWeight = 0f;
            isAligning = false;
            alignError = 0f;
            return;
        }

        timeSinceLook += deltaTime;

        // 2) 정렬해도 되는 상황인지 판단 (벽 달리기는 대기 시간과 올라가는 시간이 따로 있음)
        PlayerCameraState state = playerController != null ? playerController.CameraState : PlayerCameraState.Ground;
        bool isWallRun = state == PlayerCameraState.WallRun;

        float stateMultiplier = GetAlignStateMultiplier(state);
        float activeDelay = isWallRun ? wallRunResumeDelay : resumeDelay;
        float activeRampTime = isWallRun ? wallRunRampTime : rampTime;

        bool canAlign = autoAlignEnabled && stateMultiplier > 0f && timeSinceLook >= activeDelay;

        // 3) 이동 방향과 yaw 차이
        Vector3 flatVelocity = new Vector3(smoothedVelocity.x, 0f, smoothedVelocity.z);
        bool hasMoveDirection = flatVelocity.magnitude >= minMoveSpeed;

        alignError = 0f;

        if (hasMoveDirection)
        {
            float moveYaw = Mathf.Atan2(flatVelocity.x, flatVelocity.z) * Mathf.Rad2Deg;
            alignError = Mathf.DeltaAngle(yaw, moveYaw);
        }

        // S 입력(뒤로 이동)이거나 카메라를 향해 오는 이동이면 회전하지 않음
        bool backwardInput = inputHandler.Movement.y < -0.1f;
        bool towardCamera = Mathf.Abs(alignError) >= towardCameraAngle;

        if (!hasMoveDirection || backwardInput || towardCamera)
        {
            canAlign = false;
        }

        // 4) 세기를 서서히 올리거나 내림 (갑자기 돌지 않게)
        alignWeight = Mathf.MoveTowards(alignWeight, canAlign ? 1f : 0f, deltaTime / activeRampTime);

        if (!canAlign)
        {
            isAligning = false;
            LogAutoAlign(stateMultiplier, hasMoveDirection, backwardInput, towardCamera);
            return;
        }

        // 5) 시작 / 정지 각도 (너무 작은 차이에 계속 흔들리지 않게 이력을 둠)
        float absError = Mathf.Abs(alignError);

        if (!isAligning && absError >= startAngle) isAligning = true;
        else if (isAligning && absError <= stopAngle) isAligning = false;

        if (isAligning)
        {
            float speed = Mathf.Min(absError * followGain, maxFollowSpeed) * stateMultiplier * alignWeight;
            float step = Mathf.Min(absError, speed * deltaTime);

            yaw += Mathf.Sign(alignError) * step;
        }

        LogAutoAlign(stateMultiplier, hasMoveDirection, backwardInput, towardCamera);
    }

    /// <summary>
    /// 플레이어 위치 변화로 수평 속도를 계산해 평활함
    /// CharacterController.velocity는 루트모션 구간에서 튀므로 쓰지 않음
    /// </summary>
    private void UpdateMoveVelocity(float deltaTime)
    {
        Vector3 position = transform.position;

        if (!hasLastPosition)
        {
            lastPlayerPosition = position;
            hasLastPosition = true;
            return;
        }

        Vector3 delta = position - lastPlayerPosition;
        lastPlayerPosition = position;
        delta.y = 0f;

        // 순간이동 등 큰 이동은 무시
        if (delta.magnitude > 5f)
        {
            smoothedVelocity = Vector3.zero;
            return;
        }

        Vector3 velocity = delta / deltaTime;
        float blend = 1f - Mathf.Exp(-deltaTime / moveDirSmoothTime);

        smoothedVelocity = Vector3.Lerp(smoothedVelocity, velocity, blend);
    }

    /// <summary>
    /// 현재 상태에 따른 정렬 세기 배율. 0이면 이 상태에서는 정렬하지 않음
    /// </summary>
    private float GetAlignStateMultiplier(PlayerCameraState state)
    {
        switch (state)
        {
            case PlayerCameraState.WallRun: return wallRunMultiplier;
            case PlayerCameraState.Air: return airMultiplier;
            case PlayerCameraState.Slide:
            case PlayerCameraState.Vault:
            case PlayerCameraState.Mantle:
            case PlayerCameraState.Rolling:
                return 0f;
            default: return 1f;
        }
    }

    private void LogAutoAlign(float stateMultiplier, bool hasMoveDirection, bool backwardInput, bool towardCamera)
    {
        if (!logAutoAlign || Time.time < nextAlignLogTime) return;
        nextAlignLogTime = Time.time + 0.1f;

        Debug.Log(
            $"[AlignDiag] t={Time.time:F2} state={(playerController != null ? playerController.CameraState.ToString() : "-")} " +
            $"mult={stateMultiplier:F1} lookIdle={timeSinceLook:F2} moveDir={hasMoveDirection} S={backwardInput} toward={towardCamera} " +
            $"err={alignError:F1} aligning={isAligning} weight={alignWeight:F2} yaw={yaw:F1}");
    }

    /// <summary>
    /// 카메라 제어에 필요한 참조를 자동으로 검색함
    /// 인스펙터에서 직접 연결 하지 않아도 기본 구조를 찾을 수 있도록 보조
    /// </summary>
    private void FindReferences()
    {
        if (inputHandler == null)
        {
            inputHandler = GetComponent<InputHandler>();
        }

        if (cameraRig == null)
        {
            ParkourCameraDirector director = FindFirstObjectByType<ParkourCameraDirector>();

            if (director != null)
            {
                cameraRig = director.transform;
            }
        }
    }

    /// <summary>
    /// 현재 CameraRig 회전값을 기준으로 yaw, pitch 초기값 설정
    /// 플레이 시작시 카메라 각도가 갑자기 튀지 않도록 보정
    /// </summary>
    private void InitCameraRotation()
    {
        yaw = cameraRig.eulerAngles.y;
        pitch = NormalizeAngle(cameraRig.eulerAngles.x);
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
    }

    /// <summary>
    /// 0도에서 360도 범위의 각도를 -180도에서 180도 범위로 변환
    /// pitch 제한 계산을 안정적으로 처리하기 위해 사용
    /// </summary>
    /// <param name="angle">변환할 각도</param>
    /// <returns>-180도에서 180도 범위로 변환된 각도</returns>
    private float NormalizeAngle(float angle)
    {
        if (angle > 180f)
        {
            angle -= 360f;
        }

        return angle;
    }

    static void SetCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}