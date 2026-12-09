using System;
using UnityEngine;

/// <summary>
/// 파쿠르 카메라 연출 담당 (4단계: 슬라이드, Vault, Mantle, Rolling 프로파일 추가)
/// 이 컴포넌트는 CameraRig 오브젝트에 붙임
///
/// 역할 분담
///  - CameraRig 회전(yaw, pitch): CameraController가 마우스 입력으로 적용
///  - CameraRig 위치: 이 컴포넌트가 플레이어의 추적점으로 이동
///  - Main Camera 최종 위치, 회전, FOV: 이 컴포넌트가 매 프레임 계산해서 적용
///
/// 지상은 정지↔질주 프로파일을 속도 비율로 보간하고, 공중은 공중 프로파일로 전환
/// 벽 달리기, 슬라이드 등 나머지 상태는 3단계 이후 전용 프로파일을 추가하기 전까지 지상 구도를 사용
/// </summary>
public class ParkourCameraDirector : MonoBehaviour
{
    /// <summary>
    /// 카메라 한 구도를 이루는 값 묶음
    /// </summary>
    [Serializable]
    public struct CameraPose
    {
        [Tooltip("수직 FOV(도). Unity Camera.fieldOfView와 같은 기준. 16:9에서 가로 90도는 수직 약 59도")]
        public float verticalFov;

        [Tooltip("추적점에서 카메라까지의 거리(m)")]
        public float distance;

        [Tooltip("플레이어 발 위치 기준 추적점 높이(m)")]
        public float pivotHeight;

        [Tooltip("카메라를 오른쪽으로 옮기는 거리(m). 양수면 캐릭터가 화면 왼쪽으로 감. 0이면 끔")]
        public float shoulderOffset;

        [Tooltip("카메라 롤(도). 1단계에서는 0")]
        public float roll;

        [Tooltip("카메라 시선만 위로 드는 각도(도). 양수면 위를 봄. 카메라 위치와 입력 방향은 그대로")]
        public float pitchOffset;
    }

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private Camera targetCamera;

    [Header("Profiles (비어 있으면 아래 Fallback Pose 사용)")]
    [SerializeField] private CameraProfile idleProfile;
    [SerializeField] private CameraProfile sprintProfile;
    [SerializeField] private CameraProfile airProfile;

    [Tooltip("벽 달리기(Start, Loop). 어깨 오프셋과 롤은 크기만 넣으면 벽 쪽에 따라 방향이 자동으로 정해짐")]
    [SerializeField] private CameraProfile wallRunProfile;

    [Tooltip("슬라이드. 비우면 지상 구도 사용")]
    [SerializeField] private CameraProfile slideProfile;

    [Tooltip("Vault. 비우면 지상 구도 사용")]
    [SerializeField] private CameraProfile vaultProfile;

    [Tooltip("Mantle. 비우면 지상 구도 사용")]
    [SerializeField] private CameraProfile mantleProfile;

    [Tooltip("구르기. 비우면 지상 구도 사용")]
    [SerializeField] private CameraProfile rollingProfile;

    [Tooltip("켜면 벽 달리기 롤과 어깨 오프셋 방향을 반대로 (확인용). 기본은 벽 반대쪽으로 옮기고 벽에서 멀어지는 쪽으로 기울임")]
    [SerializeField] private bool invertWallRunSide = false;

    [Header("Fallback Pose (프로파일이 없을 때, 1단계 검증값)")]
    [SerializeField]
    private CameraPose baseline = new CameraPose
    {
        verticalFov = 59f,
        distance = 6f,
        pivotHeight = 1.4f,
        shoulderOffset = 0.4f,
        roll = 0f
    };

    [Header("Blend (전환 곡선)")]
    [Tooltip("켜면 모든 구도 전환이 처음과 끝이 부드러운 S자 곡선이 된다 (벽 달리기 최대 각도, 슬라이드 복귀 등). 끄면 이전 방식")]
    [SerializeField] private bool smoothBlendEnds = true;

    [Header("Air Distance Curve (런 점프: 시간에 따라 서서히 멀어졌다 빠르게 멀어짐)")]
    [Tooltip("켜면 공중 거리를 일정한 속도가 아니라 아래 곡선으로 늘린다. 끄면 이전 방식(전환 시간으로 접근)")]
    [SerializeField] private bool useAirDistanceCurve = true;

    [Tooltip("가로축: 공중 경과 시간 / (기준 시간 x 길이 배율), 세로축: 진입 거리에서 공중 프로파일 거리까지의 진행도(0~1). 기본은 처음에 느리고 중간에 빠르며 끝에서 멈추는 곡선")]
    [SerializeField] private AnimationCurve airDistanceCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Tooltip("평지에서 평지로 뛴 점프의 체공 시간(초) 초기값. 아래 자동 측정이 켜져 있으면 착지할 때마다 실제 값으로 갱신된다")]
    [SerializeField, Min(0.1f)] private float airReferenceTime = 0.7f;

    [Tooltip("곡선이 끝나는 시점 = 기준 시간 x 이 값. 클수록 기준 시간까지 덜 멀어지고, 그 뒤(더 아래로 떨어질 때) 더 많이 멀어진다")]
    [SerializeField, Min(1f)] private float airCurveLengthScale = 2.5f;

    [Tooltip("켜면 공중에 뜬 높이와 비슷한 높이로 착지했을 때의 체공 시간을 기준 시간으로 자동 갱신")]
    [SerializeField] private bool measureAirReference = true;

    [Tooltip("이륙 높이와 착지 높이 차이가 이 값(m) 이하일 때만 평지 점프로 보고 기준 시간 갱신")]
    [SerializeField, Min(0f)] private float flatLandingTolerance = 0.5f;

    [Header("Speed (속도 비율 = 실제 수평 속도 / moveSpeed)")]
    [Tooltip("지상 정지↔질주 보간에 쓰는 속도 비율의 부드러움(초)")]
    [SerializeField, Min(0f)] private float speedRatioSmoothTime = 0.15f;

    [Tooltip("MovementController를 찾지 못했을 때 쓰는 기준 속도")]
    [SerializeField, Min(0.1f)] private float fallbackMoveSpeed = 7f;

    [Header("Speed Layer (질주 속도를 넘는 가속분 연출)")]
    [Tooltip("이 속도 비율부터 추가 FOV와 거리가 붙기 시작")]
    [SerializeField, Min(0f)] private float speedLayerStartRatio = 1f;

    [Tooltip("속도 비율 상한(이 값에서 추가량 최대)")]
    [SerializeField, Min(0.1f)] private float speedLayerMaxRatio = 1.5f;

    [SerializeField, Min(0f)] private float extraFovMax = 6f;
    [SerializeField, Min(0f)] private float extraDistanceMax = 0.6f;

    [Header("Follow (위치 추적 지연, 초)")]
    [Tooltip("수평 추적 지연. 클수록 질주 중 카메라가 뒤로 처짐. 마우스 회전에는 영향 없음")]
    [SerializeField, Min(0f)] private float horizontalSmoothTime = 0.05f;

    [Tooltip("수직 추적 지연. 점프와 착지의 위아래 흔들림을 완화")]
    [SerializeField, Min(0f)] private float verticalSmoothTime = 0.12f;

    [Tooltip("추적점이 이 거리(m) 이상 한 번에 벌어지면 지연 없이 즉시 붙음 (리스폰, 순간이동)")]
    [SerializeField, Min(0f)] private float snapDistance = 5f;

    [Header("Collision")]
    [Tooltip("카메라가 뚫지 않을 레이어. 플레이어 레이어는 반드시 제외할 것")]
    [SerializeField] private LayerMask collisionMask = ~0;

    [SerializeField, Min(0.01f)] private float collisionRadius = 0.3f;

    [Tooltip("켜면 플레이어 오브젝트의 자식 콜라이더는 카메라 충돌에서 무시 (레이어 설정이 빠져도 안전)")]
    [SerializeField] private bool ignorePlayerColliders = true;

    [Tooltip("충돌로 줄어들 수 있는 최소 거리(m)")]
    [SerializeField, Min(0f)] private float minDistance = 1f;

    [Tooltip("벽과 카메라 사이에 남기는 여유(m)")]
    [SerializeField, Min(0f)] private float collisionSkin = 0.05f;

    [Tooltip("충돌이 풀린 뒤 거리가 원래대로 돌아오는 시간(초). 줄어들 때는 벽을 뚫지 않도록 즉시 줄어듦")]
    [SerializeField, Min(0f)] private float distanceRecoverTime = 0.35f;

    [Header("Debug")]
    [SerializeField] private bool drawGizmos = true;

    [Tooltip("켜면 콘솔에 카메라 상태를 일정 간격으로 출력 (슬라이드 원인 확인용)")]
    [SerializeField] private bool logCamera = false;

    [Tooltip("로그 출력 간격(초)")]
    [SerializeField, Min(0.02f)] private float logInterval = 0.1f;

    // 지연이 적용된 추적점
    private Vector3 smoothedPivot;
    private Vector3 horizontalPivotVelocity;
    private float verticalPivotVelocity;

    // 충돌이 반영된 현재 카메라 거리
    private float currentDistance;
    private float distanceVelocity;

    private bool initialized;

    // 디버그 로그용
    private float nextLogTime;
    private Collider lastHitCollider; // 로그용 이름은 로그를 찍을 때만 만든다 (매 프레임 문자열 할당 방지)
    private float lastHitDistance = -1f;
    private bool lastWasBlocked;
    private PlayerCameraState lastLoggedState;
    private Vector3 logPrevPosition;

    // 프로파일 보간 상태
    private CameraPose currentPose;
    private float fovVelocity, distanceBaseVelocity, pivotHeightVelocity, shoulderVelocity, rollVelocity, pitchOffsetVelocity;

    // 2단 보간(처음과 끝을 부드럽게)용 중간 구도와 속도
    private CameraPose stagePose;
    private float stageFovVelocity, stageDistanceVelocity, stagePivotVelocity, stageShoulderVelocity, stageRollVelocity, stagePitchVelocity;

    // 공중 거리 곡선용
    private float airStartDistance;
    private float airTakeoffY;
    private float measuredAirReference;

    // 속도 비율 계산용
    private PlayerController playerController;
    private MovementController movementController;
    private Vector3 lastPlayerPosition;
    private float rawSpeedRatio;
    private float speedRatio;
    private float speedRatioVelocity;

    // 프로파일 범주(0 지상, 1 공중, 2 벽 달리기)가 바뀔 때 정해지는 전환 시간
    private int lastCategory;
    private float activeBlendTime = 0.25f;
    private float categoryEnterTime;

    private readonly RaycastHit[] hitBuffer = new RaycastHit[16];

    // 로그에 마우스 입력값을 같이 찍기 위한 참조
    private InputHandler inputHandler;

    // 로그에 yaw 자동 정렬 상태를 같이 찍기 위한 참조
    private CameraController cameraController;

    public CameraPose Baseline => baseline;
    public float SpeedRatio => speedRatio;

    private void Reset()
    {
        FindReferences();
    }

    private void Awake()
    {
        measuredAirReference = airReferenceTime;
        FindReferences();
    }

    private void FindReferences()
    {
        if (targetCamera == null)
        {
            targetCamera = GetComponentInChildren<Camera>();
        }

        if (player == null)
        {
            PlayerController found = FindFirstObjectByType<PlayerController>();

            if (found != null)
            {
                player = found.transform;
            }
        }

        if (playerController == null && player != null)
        {
            playerController = player.GetComponent<PlayerController>();
        }

        if (movementController == null && player != null)
        {
            movementController = player.GetComponent<MovementController>();
        }
    }

    private void LateUpdate()
    {
        if (player == null || targetCamera == null) return;

        if (playerController == null || movementController == null) FindReferences();

        float deltaTime = Time.deltaTime;

        UpdateSpeedRatio(deltaTime);

        CameraPoseTarget target = GetTargetPose();

        if (!initialized)
        {
            currentPose = target.pose;
            stagePose = target.pose;
        }
        else
        {
            BlendPose(target.pose, target.transitionTime, target.rollTime, deltaTime);
            ApplyAirDistanceCurve();
        }

        CameraPose pose = currentPose;
        pose.verticalFov += target.extraFov;
        pose.distance += target.extraDistance;

        Vector3 pivotTarget = player.position + Vector3.up * pose.pivotHeight;

        if (!initialized || (pivotTarget - smoothedPivot).sqrMagnitude > snapDistance * snapDistance)
        {
            SnapTo(pivotTarget, pose);
        }

        UpdatePivot(pivotTarget, deltaTime);

        // 리그 위치는 추적점, 회전은 CameraController가 정한 yaw와 pitch를 그대로 사용
        transform.position = smoothedPivot;
        Quaternion rigRotation = transform.rotation;

        // 어깨 오프셋과 거리로 목표 카메라 위치 계산 (리그 로컬 기준)
        Vector3 localOffset = new Vector3(pose.shoulderOffset, 0f, -pose.distance);
        float fullDistance = localOffset.magnitude;
        Vector3 direction = fullDistance > 0.0001f
            ? (rigRotation * localOffset) / fullDistance
            : -(rigRotation * Vector3.forward);

        float allowedDistance = GetCollisionDistance(smoothedPivot, direction, fullDistance);
        UpdateDistance(allowedDistance, deltaTime);

        Vector3 cameraPosition = smoothedPivot + direction * currentDistance;
        // 시선 들기(pitchOffset)는 리그 기준, 롤은 그 뒤 시선 축 기준. 위치와 입력 방향에는 영향 없음
        Quaternion cameraRotation = rigRotation
            * Quaternion.Euler(-pose.pitchOffset, 0f, 0f)
            * Quaternion.Euler(0f, 0f, pose.roll);

        targetCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
        targetCamera.fieldOfView = pose.verticalFov;
        lastPlayerPosition = player.position;

        if (logCamera)
        {
            LogState(pivotTarget, fullDistance, allowedDistance, rigRotation, cameraPosition);
        }
    }

    /// <summary>
    /// 막힘이 시작되거나 끝나는 순간은 즉시, 그 외에는 logInterval마다 한 줄 출력
    /// </summary>
    private void LogState(
        Vector3 pivotTarget,
        float fullDistance,
        float allowedDistance,
        Quaternion rigRotation,
        Vector3 cameraPosition)
    {
        bool blocked = allowedDistance < fullDistance - 0.01f;
        bool changed = blocked != lastWasBlocked;

        PlayerCameraState currentState = playerController != null
            ? playerController.CameraState
            : PlayerCameraState.Ground;
        bool stateChanged = currentState != lastLoggedState;
        lastLoggedState = currentState;
        lastWasBlocked = blocked;

        if (!changed && !stateChanged && Time.time < nextLogTime) return;
        nextLogTime = Time.time + logInterval;

        float pitch = rigRotation.eulerAngles.x;
        if (pitch > 180f) pitch -= 360f;

        if (inputHandler == null)
        {
            inputHandler = FindFirstObjectByType<InputHandler>();
        }

        Vector2 look = inputHandler != null ? inputHandler.Look : Vector2.zero;

        if (cameraController == null)
        {
            cameraController = FindFirstObjectByType<CameraController>();
        }

        string hitName = lastHitCollider != null
            ? $"{lastHitCollider.name}[layer={LayerMask.LayerToName(lastHitCollider.gameObject.layer)}, root={lastHitCollider.transform.root.name}]"
            : "-";

        string alignText = cameraController != null
            ? $"{(cameraController.IsAutoAligning ? "ON" : "off")}(w={cameraController.AlignWeight:F2},err={cameraController.AlignError:F0})"
            : "-";

        // 방향 진단: 0이면 카메라가 보는 방향과 같다 (+는 오른쪽, -는 왼쪽)
        float camYaw = rigRotation.eulerAngles.y;
        float faceDelta = Mathf.DeltaAngle(camYaw, player.eulerAngles.y);

        Vector3 moved = player.position - logPrevPosition;
        moved.y = 0f;
        float moveDelta = moved.sqrMagnitude > 0.0001f
            ? Mathf.DeltaAngle(camYaw, Quaternion.LookRotation(moved).eulerAngles.y)
            : 0f;
        logPrevPosition = player.position;

        float cameraRoll = targetCamera.transform.eulerAngles.z;
        if (cameraRoll > 180f) cameraRoll -= 360f;

        Debug.Log(
            $"[CamDiag] t={Time.time:F2} state={(playerController != null ? playerController.CameraState.ToString() : "-")} spd={speedRatio:F2} fov={currentPose.verticalFov:F1} look=({look.x:F1},{look.y:F1}) {(stateChanged ? "STATE-CHANGE " : "")}{(changed ? (blocked ? "BLOCK-START " : "BLOCK-END ") : "")}" +
            $"pitch={pitch:F1} " +
            $"playerY={player.position.y:F2} pivotTargetY={pivotTarget.y:F2} pivotY={smoothedPivot.y:F2} " +
            $"dist={currentDistance:F2}/{fullDistance:F2} allowed={allowedDistance:F2} " +
            $"hit={hitName}({lastHitDistance:F2}) " +
            $"camY={cameraPosition.y:F2} camToPlayer={Vector3.Distance(cameraPosition, player.position):F2} " +
            $"faceDelta={faceDelta:F0} moveDelta={moveDelta:F0} roll={cameraRoll:F1} " +
            $"align={alignText}");
    }

    private struct CameraPoseTarget
    {
        public CameraPose pose;
        public float transitionTime;
        public float rollTime;
        public float extraFov;
        public float extraDistance;
    }

    /// <summary>
    /// 실제 위치 변화량으로 수평 속도 비율을 계산 (루트모션, 파쿠르 이동도 반영)
    /// </summary>
    private void UpdateSpeedRatio(float deltaTime)
    {
        if (!initialized || deltaTime <= 0.0001f)
        {
            lastPlayerPosition = player.position;
            return;
        }

        Vector3 delta = player.position - lastPlayerPosition;
        delta.y = 0f;

        float speed = delta.magnitude / deltaTime;

        // 순간이동 등 비정상적으로 큰 이동은 무시
        if (delta.magnitude > snapDistance) speed = 0f;

        float reference = movementController != null ? movementController.MoveSpeed : fallbackMoveSpeed;
        rawSpeedRatio = Mathf.Clamp(speed / Mathf.Max(0.1f, reference), 0f, 1.5f);

        speedRatio = Mathf.SmoothDamp(
            speedRatio,
            rawSpeedRatio,
            ref speedRatioVelocity,
            speedRatioSmoothTime,
            Mathf.Infinity,
            deltaTime);
    }

    /// <summary>
    /// 상태에 대응하는 프로파일. 지상(Ground)과 프로파일이 없는 상태는 null
    /// </summary>
    private CameraProfile GetProfile(PlayerCameraState state)
    {
        switch (state)
        {
            case PlayerCameraState.Air: return airProfile;
            case PlayerCameraState.WallRun: return wallRunProfile;
            case PlayerCameraState.Slide: return slideProfile;
            case PlayerCameraState.Vault: return vaultProfile;
            case PlayerCameraState.Mantle: return mantleProfile;
            case PlayerCameraState.Rolling: return rollingProfile;
            default: return null;
        }
    }

    /// <summary>
    /// 전용 프로파일이 없는 상태는 지상 구도로 처리
    /// </summary>
    private PlayerCameraState GetEffectiveState(PlayerCameraState state)
    {
        return GetProfile(state) != null ? state : PlayerCameraState.Ground;
    }

    /// <summary>
    /// 프로파일 범주가 바뀌는 순간 전환 시간을 정한다.
    /// 특수 프로파일로 들어가면 그 프로파일의 transitionIn, 지상으로 돌아오면 직전 프로파일의 transitionOut
    /// </summary>
    private void UpdateBlendCategory(PlayerCameraState state)
    {
        int category = (int)GetEffectiveState(state);


        if (category == lastCategory) return;

        // 공중으로 들어갈 때: 곡선의 시작 거리와 이륙 높이 기억
        if (category == (int)PlayerCameraState.Air)
        {
            airStartDistance = currentPose.distance;
            airTakeoffY = player != null ? player.position.y : 0f;
        }

        // 공중에서 지상(또는 구르기)으로 바뀔 때: 평지 점프였다면 체공 시간을 기준 시간으로 기록
        if (lastCategory == (int)PlayerCameraState.Air
            && (category == (int)PlayerCameraState.Ground || category == (int)PlayerCameraState.Rolling)
            && measureAirReference && player != null)
        {
            float airTime = Time.time - categoryEnterTime;
            bool flat = Mathf.Abs(player.position.y - airTakeoffY) <= flatLandingTolerance;

            if (flat && airTime >= 0.2f && airTime <= 2f)
            {
                measuredAirReference = airTime;
            }
        }

        CameraProfile entering = GetProfile((PlayerCameraState)category);
        CameraProfile leaving = GetProfile((PlayerCameraState)lastCategory);

        if (entering != null) activeBlendTime = entering.transitionIn;
        else if (leaving != null) activeBlendTime = leaving.transitionOut;

        lastCategory = category;
        categoryEnterTime = Time.time;
    }

    /// <summary>
    /// 벽 달리기 구도. 프로파일의 어깨 오프셋과 롤은 크기만 쓰고 방향은 벽 쪽으로 정함
    /// 기본: 카메라는 벽 반대쪽으로 옮겨가고, 벽에서 멀어지는 쪽으로 기움
    /// </summary>
    private CameraPose GetWallRunPose()
    {
        CameraPose pose = ToPose(wallRunProfile);

        // 벽 오른쪽 +1, 왼쪽 -1
        int wallSide = playerController != null ? playerController.WallRunSide : 0;
        float awayFromWall = (invertWallRunSide ? 1f : -1f) * wallSide;

        // 카메라 오른쪽 이동은 양수. 벽이 오른쪽이면 왼쪽(음수)으로 옮김
        pose.shoulderOffset = Mathf.Abs(pose.shoulderOffset) * awayFromWall;

        // Unity에서 +Z 롤은 카메라 윗방향이 왼쪽으로 기움. 벽이 오른쪽이면 +롤 (벽에서 멀어지는 쪽)
        pose.roll = Mathf.Abs(pose.roll) * -awayFromWall;

        return pose;
    }

    /// <summary>
    /// 롤 펄스: 진입 후 rollPeakTime 동안은 최대 롤, 그 뒤에는 최대 롤 x rollSettleRatio로 풀림
    /// rollPeakTime이 0이면 쓰지 않음(롤 계속 유지)
    /// </summary>
    private void ApplyRollPulse(CameraProfile profile, ref CameraPoseTarget result)
    {
        if (profile.rollPeakTime <= 0f) return;

        if (Time.time - categoryEnterTime >= profile.rollPeakTime)
        {
            result.pose.roll = profile.roll * profile.rollSettleRatio;
            result.rollTime = profile.rollSettleTime;
        }
    }

    private CameraPoseTarget GetTargetPose()
    {
        PlayerCameraState state = playerController != null
            ? playerController.CameraState
            : PlayerCameraState.Ground;

        CameraPoseTarget result = new CameraPoseTarget();

        UpdateBlendCategory(state);

        if (state == PlayerCameraState.WallRun && wallRunProfile != null)
        {
            result.pose = GetWallRunPose();
        }
        else if (GetProfile(state) != null)
        {
            CameraProfile profile = GetProfile(state);
            result.pose = ToPose(profile);
            ApplyRollPulse(profile, ref result);
            // 전환 시간은 아래에서 activeBlendTime으로 정함
        }
        else if (idleProfile != null && sprintProfile != null)
        {
            // 전용 프로파일이 없는 상태는 지상 구도 사용
            float t = Mathf.Clamp01(speedRatio);
            result.pose = LerpPose(ToPose(idleProfile), ToPose(sprintProfile), t);
        }
        else
        {
            result.pose = baseline;
        }

        result.transitionTime = activeBlendTime;
        if (result.rollTime <= 0f) result.rollTime = activeBlendTime;

        // 속도 레이어: 질주 기본 속도를 넘는 가속분만큼 FOV와 거리를 추가
        float layer = Mathf.InverseLerp(speedLayerStartRatio, speedLayerMaxRatio, speedRatio);
        result.extraFov = extraFovMax * layer;
        result.extraDistance = extraDistanceMax * layer;

        return result;
    }

    /// <summary>
    /// 목표 구도로 각 값을 부드럽게 접근. 전환 시간은 목표 프로파일의 transitionIn
    /// </summary>
    private void BlendPose(CameraPose target, float time, float rollTime, float deltaTime)
    {
        if (!smoothBlendEnds)
        {
            currentPose.verticalFov = Mathf.SmoothDamp(currentPose.verticalFov, target.verticalFov, ref fovVelocity, time, Mathf.Infinity, deltaTime);
            currentPose.distance = Mathf.SmoothDamp(currentPose.distance, target.distance, ref distanceBaseVelocity, time, Mathf.Infinity, deltaTime);
            currentPose.pivotHeight = Mathf.SmoothDamp(currentPose.pivotHeight, target.pivotHeight, ref pivotHeightVelocity, time, Mathf.Infinity, deltaTime);
            currentPose.shoulderOffset = Mathf.SmoothDamp(currentPose.shoulderOffset, target.shoulderOffset, ref shoulderVelocity, time, Mathf.Infinity, deltaTime);
            currentPose.roll = Mathf.SmoothDamp(currentPose.roll, target.roll, ref rollVelocity, rollTime, Mathf.Infinity, deltaTime);
            currentPose.pitchOffset = Mathf.SmoothDamp(currentPose.pitchOffset, target.pitchOffset, ref pitchOffsetVelocity, time, Mathf.Infinity, deltaTime);
            return;
        }

        // 2단 보간: 목표를 먼저 한 번 부드럽게 만든 뒤 한 번 더 따라간다.
        // 한 번만 쓰면 움직임이 갑자기 시작하지만, 두 번 쓰면 시작과 끝이 모두 완만한 S자가 된다.
        float h = Mathf.Max(0.01f, time * 0.5f);
        float rh = Mathf.Max(0.01f, rollTime * 0.5f);

        stagePose.verticalFov = Mathf.SmoothDamp(stagePose.verticalFov, target.verticalFov, ref stageFovVelocity, h, Mathf.Infinity, deltaTime);
        stagePose.distance = Mathf.SmoothDamp(stagePose.distance, target.distance, ref stageDistanceVelocity, h, Mathf.Infinity, deltaTime);
        stagePose.pivotHeight = Mathf.SmoothDamp(stagePose.pivotHeight, target.pivotHeight, ref stagePivotVelocity, h, Mathf.Infinity, deltaTime);
        stagePose.shoulderOffset = Mathf.SmoothDamp(stagePose.shoulderOffset, target.shoulderOffset, ref stageShoulderVelocity, h, Mathf.Infinity, deltaTime);
        stagePose.roll = Mathf.SmoothDamp(stagePose.roll, target.roll, ref stageRollVelocity, rh, Mathf.Infinity, deltaTime);
        stagePose.pitchOffset = Mathf.SmoothDamp(stagePose.pitchOffset, target.pitchOffset, ref stagePitchVelocity, h, Mathf.Infinity, deltaTime);

        currentPose.verticalFov = Mathf.SmoothDamp(currentPose.verticalFov, stagePose.verticalFov, ref fovVelocity, h, Mathf.Infinity, deltaTime);
        currentPose.distance = Mathf.SmoothDamp(currentPose.distance, stagePose.distance, ref distanceBaseVelocity, h, Mathf.Infinity, deltaTime);
        currentPose.pivotHeight = Mathf.SmoothDamp(currentPose.pivotHeight, stagePose.pivotHeight, ref pivotHeightVelocity, h, Mathf.Infinity, deltaTime);
        currentPose.shoulderOffset = Mathf.SmoothDamp(currentPose.shoulderOffset, stagePose.shoulderOffset, ref shoulderVelocity, h, Mathf.Infinity, deltaTime);
        currentPose.roll = Mathf.SmoothDamp(currentPose.roll, stagePose.roll, ref rollVelocity, rh, Mathf.Infinity, deltaTime);
        currentPose.pitchOffset = Mathf.SmoothDamp(currentPose.pitchOffset, stagePose.pitchOffset, ref pitchOffsetVelocity, h, Mathf.Infinity, deltaTime);
    }

    /// <summary>
    /// 공중 구도의 거리를 곡선으로 늘린다.
    /// 평지에서 평지로 뛴 시간(기준 시간)까지는 천천히, 그보다 오래 떨어지면 점점 빠르게 멀어지다가 공중 프로파일 거리에서 멈춘다.
    /// 지상으로 돌아올 때는 일반 전환(transitionOut)으로 가까워진다.
    /// </summary>
    private void ApplyAirDistanceCurve()
    {
        if (!useAirDistanceCurve || airProfile == null || airDistanceCurve == null) return;
        if (lastCategory != (int)PlayerCameraState.Air) return;

        float length = Mathf.Max(0.1f, measuredAirReference * airCurveLengthScale);
        float u = Mathf.Clamp01((Time.time - categoryEnterTime) / length);
        float progress = Mathf.Clamp01(airDistanceCurve.Evaluate(u));

        currentPose.distance = Mathf.Lerp(airStartDistance, airProfile.distance, progress);
        distanceBaseVelocity = 0f;

        // 2단 보간의 중간값도 맞춰 두어 공중이 끝날 때 거리가 튀지 않게 한다
        stagePose.distance = currentPose.distance;
        stageDistanceVelocity = 0f;
    }

    private static CameraPose ToPose(CameraProfile profile)
    {
        return new CameraPose
        {
            verticalFov = profile.verticalFov,
            distance = profile.distance,
            pivotHeight = profile.pivotHeight,
            shoulderOffset = profile.shoulderOffset,
            roll = profile.roll,
            pitchOffset = profile.pitchOffset
        };
    }

    private static CameraPose LerpPose(CameraPose a, CameraPose b, float t)
    {
        return new CameraPose
        {
            verticalFov = Mathf.Lerp(a.verticalFov, b.verticalFov, t),
            distance = Mathf.Lerp(a.distance, b.distance, t),
            pivotHeight = Mathf.Lerp(a.pivotHeight, b.pivotHeight, t),
            shoulderOffset = Mathf.Lerp(a.shoulderOffset, b.shoulderOffset, t),
            roll = Mathf.Lerp(a.roll, b.roll, t),
            pitchOffset = Mathf.Lerp(a.pitchOffset, b.pitchOffset, t)
        };
    }

    /// <summary>
    /// 지연 없이 추적점과 거리를 즉시 맞춤
    /// </summary>
    private void SnapTo(Vector3 pivot, CameraPose pose)
    {
        smoothedPivot = pivot;
        horizontalPivotVelocity = Vector3.zero;
        verticalPivotVelocity = 0f;

        currentDistance = new Vector2(pose.shoulderOffset, pose.distance).magnitude;
        distanceVelocity = 0f;

        initialized = true;
    }

    /// <summary>
    /// 수평과 수직을 따로 지연시켜 추적점을 갱신
    /// </summary>
    private void UpdatePivot(Vector3 pivotTarget, float deltaTime)
    {
        Vector3 flatCurrent = new Vector3(smoothedPivot.x, 0f, smoothedPivot.z);
        Vector3 flatTarget = new Vector3(pivotTarget.x, 0f, pivotTarget.z);

        flatCurrent = Vector3.SmoothDamp(
            flatCurrent,
            flatTarget,
            ref horizontalPivotVelocity,
            horizontalSmoothTime,
            Mathf.Infinity,
            deltaTime);

        float y = Mathf.SmoothDamp(
            smoothedPivot.y,
            pivotTarget.y,
            ref verticalPivotVelocity,
            verticalSmoothTime,
            Mathf.Infinity,
            deltaTime);

        smoothedPivot = new Vector3(flatCurrent.x, y, flatCurrent.z);
    }

    /// <summary>
    /// 추적점에서 카메라 방향으로 구를 쏴서 벽에 막히지 않는 최대 거리를 계산
    /// </summary>
    private float GetCollisionDistance(Vector3 origin, Vector3 direction, float fullDistance)
    {
        int count = Physics.SphereCastNonAlloc(
            origin,
            collisionRadius,
            direction,
            hitBuffer,
            fullDistance,
            collisionMask,
            QueryTriggerInteraction.Ignore);

        // 플레이어 자신(자식 콜라이더 포함)은 제외하고 가장 가까운 충돌을 찾음
        float nearest = float.MaxValue;
        Collider nearestCollider = null;

        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = hitBuffer[i].collider;

            if (hitCollider == null) continue;
            if (ignorePlayerColliders && player != null && hitCollider.transform.IsChildOf(player)) continue;

            if (hitBuffer[i].distance < nearest)
            {
                nearest = hitBuffer[i].distance;
                nearestCollider = hitCollider;
            }
        }

        if (nearestCollider == null)
        {
            lastHitCollider = null;
            lastHitDistance = -1f;
            return fullDistance;
        }

        lastHitCollider = nearestCollider;
        lastHitDistance = nearest;

        return Mathf.Clamp(nearest - collisionSkin, Mathf.Min(minDistance, fullDistance), fullDistance);
    }

    /// <summary>
    /// 줄어들 때는 즉시(벽 관통 방지), 늘어날 때만 부드럽게 복귀
    /// </summary>
    private void UpdateDistance(float allowedDistance, float deltaTime)
    {
        if (allowedDistance < currentDistance)
        {
            currentDistance = allowedDistance;
            distanceVelocity = 0f;
            return;
        }

        currentDistance = Mathf.SmoothDamp(
            currentDistance,
            allowedDistance,
            ref distanceVelocity,
            distanceRecoverTime,
            Mathf.Infinity,
            deltaTime);
    }

    private void OnDrawGizmosSelected()
    {
        if (!drawGizmos || !initialized) return;

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(smoothedPivot, 0.1f);

        if (targetCamera != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(smoothedPivot, targetCamera.transform.position);
            Gizmos.DrawWireSphere(targetCamera.transform.position, collisionRadius);
        }
    }
}