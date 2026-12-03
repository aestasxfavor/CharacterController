using UnityEngine;

public class PlayerAnimationController : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private CharacterController characterController;
    [SerializeField] private GroundDetector groundDetector;
    [SerializeField] private JumpController jumpController;
    [SerializeField] private MovementController movementController;
    [SerializeField] private PlayerController playerController;     // 추가: Root Motion 전달 대상

    [Header("Slide")]
    // Slide_Start 구간의 Animator 재생 속도 배율. 이동 거리(약 2.8m)는 그대로이고 시간만 변한다.
    // 1.0 = 원래 속도(평균 약 4.1 m/s), 1.5 = 평균 약 6.2 m/s(0.45초), 1.95 = 평균 약 8 m/s(0.34초)
    [SerializeField, Range(1f, 2f)] private float slideStartPlaybackSpeed = 1.5f;

    [Header("Slide Tilt")]
    // 슬라이드 중 몸(Hips)을 지면 법선에 맞춰 기울인다. 경사에서 수평으로 누운 자세 때문에 팔이 지면에 묻히는 것을 막는다.
    // 0 = 기울이지 않음, 1 = 지면에 완전히 맞춤
    [SerializeField, Range(0f, 1f)] private float slideTiltAmount = 1f;
    // 기울기가 따라가는 속도. 클수록 빨리 맞춘다 (1/초)
    [SerializeField, Min(0f)] private float slideTiltResponse = 12f;
    [Tooltip("기울기가 풀릴 때(경사 끝에서 평지로 나갈 때)의 속도. 클수록 빨리 풀린다. 평지에서 발이 바닥 아래로 들어가는 시간을 줄인다.")]
    [SerializeField, Min(0f)] private float slideTiltReleaseResponse = 30f;
    [Tooltip("경사 30도 기준으로 Hips를 지면 법선 반대 방향(아래)으로 누르는 거리(m). 경사 각도에 비례하며 평지에서는 0이다. 캡슐 형태 때문에 경사에서 몸이 뜨는 만큼을 상쇄한다.")]
    [SerializeField, Min(0f)] private float slideTiltSinkPer30Deg = 0.10f;

    private readonly int SpeedHash = Animator.StringToHash("Speed");
    private readonly int YSpeedHash = Animator.StringToHash("YSpeed");
    private readonly int IsAirborneHash = Animator.StringToHash("IsAirborne");
    private readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
    private readonly int IsLandingHash = Animator.StringToHash("IsLanding");
    private readonly int HasMoveInputHash = Animator.StringToHash("HasMoveInput");
    private readonly int MotionStateHash = Animator.StringToHash("MotionState");
    private readonly int SlideHoldHash = Animator.StringToHash("SlideHold");
    private readonly int WallRightHash = Animator.StringToHash("WallRight");
    private readonly int WallRunHoldHash = Animator.StringToHash("WallRunHold");
    private readonly string IdleJumpTrigger = "IdleJumpTrigger";

    // 착지 프레임 Animation Event가 열어주는 종료 구간 플래그
    public bool ParkourExitWindowOpened { get; private set; }

    // 마지막 프레임의 루트모션 속도 (파쿠르 종료 시 MovementController에 인계)
    public Vector3 RootMotionVelocity { get; private set; }

    // 상태 전환 첫 프레임의 루트모션 1회를 버린다 (실제 로직, 제거 금지)
    public bool SkipNextRootMotion;

    private bool slideTiltActive;
    private Vector3 slideTiltNormal = Vector3.up;
    private Quaternion slideTilt = Quaternion.identity;
    private Transform hipsBone;

    // 월런 기울임 (Hips를 벽 접촉점 중심으로 벽 쪽으로 회전). 캡슐, 루트모션에는 영향이 없다.
    private float wallRunTiltTarget;
    private float wallRunTiltCurrent;
    private Vector3 wallRunTiltDirection = Vector3.forward;
    private Vector3 wallRunTiltPivot;
    private const float WallRunTiltResponse = 10f;

    // 월런 벽 쪽 손 IK. 손을 벽 면에서 일정 거리까지 끌어당긴다. Animator Base Layer의 IK Pass가 켜져 있어야 한다.
    private const float WallRunHandIKResponse = 14f;
    private bool wallRunHandRight;
    private bool wallRunHandActive;
    private float wallRunHandWeight;
    private Vector3 wallRunHandWallPoint;
    private Vector3 wallRunHandWallNormal = Vector3.forward;
    private float wallRunHandDepth;

    private void Reset()
    {
        characterController = GetComponent<CharacterController>();
        groundDetector = GetComponent<GroundDetector>();
        jumpController = GetComponent<JumpController>();
        movementController = GetComponent<MovementController>();
        animator = GetComponent<Animator>();
        playerController = GetComponentInParent<PlayerController>();
    }

    private void Awake()
    {
        if (characterController == null)
            characterController = GetComponent<CharacterController>();

        if (groundDetector == null)
            groundDetector = GetComponent<GroundDetector>();

        if (jumpController == null)
            jumpController = GetComponent<JumpController>();

        if (movementController == null)
            movementController = GetComponent<MovementController>();

        if (animator == null)
            animator = GetComponent<Animator>();

        // 추가
        if (playerController == null)
            playerController = GetComponentInParent<PlayerController>();
    }

    private void Update()
    {
        if (!IsAnimationReady()) return;

        UpdateMoveSpeed();

        SetYSpeed(jumpController.VerticalVelocity);
        SetGrounded(groundDetector.IsGrounded);
    }

    // Vault 중 Root Motion 전달
    private void OnAnimatorMove()
    {
        if (animator == null) return;

        // 프레임 루트모션 속도 기록
        RootMotionVelocity = Time.deltaTime > 0f ? animator.deltaPosition / Time.deltaTime : Vector3.zero;

        if (SkipNextRootMotion)
        {
            SkipNextRootMotion = false;
            RootMotionVelocity = Vector3.zero;
            return;
        }

        // 파쿠르 상태가 아니면 루트모션을 위치에 반영하지 않는다
        if (playerController == null || !playerController.IsParkourActive)
        {
            return;
        }

        // 상태가 루트모션을 받지 않으면(코드 이동) 클립의 이동량은 버린다
        if (!playerController.ParkourAcceptsRootMotion)
        {
            return;
        }

        // 상태가 이동량을 가공한다 (예: Wall Run은 달리는 방향 성분만 사용)
        playerController.ApplyParkourRootMotion(
            playerController.FilterParkourRootMotion(animator.deltaPosition));
    }

    private void UpdateMoveSpeed()
    {
        float normalizedSpeed = movementController.CurrentHorizontalSpeed / movementController.MoveSpeed;

        normalizedSpeed = Mathf.Clamp01(normalizedSpeed);

        SetSpeed(normalizedSpeed);
    }

    public void SetSpeed(float value)
    {
        if (animator == null) return;

        animator.SetFloat(SpeedHash, value, 0.05f, Time.deltaTime);
    }

    public PlayerMotion CurrentMotion { get; private set; }

    public void SetMotion(PlayerMotion motion)
    {
        CurrentMotion = motion;

        if (animator == null) return;

        animator.SetInteger(MotionStateHash, (int)motion);
    }

    public void SetSlideHold(bool value)
    {
        if (animator == null) return;

        animator.SetBool(SlideHoldHash, value);
    }

    // ---------- Wall Run ----------

    // 벽이 오른쪽이면 true (Left / Right 클립 선택)
    public void SetWallRight(bool value)
    {
        if (animator == null) return;

        animator.SetBool(WallRightHash, value);
    }

    // Wall Run 유지 중이면 true, 종료하면 false (Start / Loop에서 End로 넘어가는 조건)
    public void SetWallRunHold(bool value)
    {
        if (animator == null) return;

        animator.SetBool(WallRunHoldHash, value);
    }

    // Animator State 이름: WallRun_Left_Start / Loop / End, WallRun_Right_Start / Loop / End
    public bool IsInWallRunStart()
    {
        return IsCurrentState("WallRun_Left_Start") || IsCurrentState("WallRun_Right_Start");
    }

    public bool IsInWallRunLoop()
    {
        return IsCurrentState("WallRun_Left_Loop") || IsCurrentState("WallRun_Right_Loop");
    }

    public bool IsInWallRunEnd()
    {
        return IsCurrentState("WallRun_Left_End") || IsCurrentState("WallRun_Right_End");
    }

    // End로 전환 중이거나 End를 재생 중인가 (전환 중이면 도착 상태 기준)
    public bool IsEnteringOrInWallRunEnd()
    {
        return IsInWallRunEnd() ||
               IsNextState("WallRun_Left_End") ||
               IsNextState("WallRun_Right_End");
    }

    // End 진행률. 현재 상태가 End가 아니면 0 (End -> Basic 전환 중에는 End 진행률을 그대로 돌려준다)
    public float WallRunEndNormalizedTime()
    {
        if (animator == null || !IsInWallRunEnd()) return 0f;

        return animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
    }

    // ---------- 진단 로그용 (diag v4, 정리 때 삭제) ----------

    public static readonly string[] DiagBoneNames =
    {
        "Hips", "Head",
        "L.UpLeg", "R.UpLeg", "L.LowLeg", "R.LowLeg", "L.Foot", "R.Foot", "L.Toes", "R.Toes",
        "L.LowArm", "R.LowArm", "L.Hand", "R.Hand"
    };

    private static readonly HumanBodyBones[] DiagBones =
    {
        HumanBodyBones.Hips, HumanBodyBones.Head,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
        HumanBodyBones.LeftHand, HumanBodyBones.RightHand
    };

    /// <summary>
    /// 각 뼈가 벽 면에서 얼마나 떨어져 있는지 구한다 (m).
    /// 양수 = 벽 바깥(캐릭터 쪽), 음수 = 벽 안쪽(파묻힘).
    /// 값은 DiagBoneNames 순서. 뼈를 못 찾으면 false.
    /// </summary>
    public bool GetBoneWallDepths(Vector3 wallPoint, Vector3 wallNormal, float[] result)
    {
        if (animator == null || result == null || result.Length < DiagBones.Length)
            return false;

        for (int i = 0; i < DiagBones.Length; i++)
        {
            Transform bone = animator.GetBoneTransform(DiagBones[i]);

            if (bone == null)
            {
                result[i] = float.NaN;
                continue;
            }

            result[i] = Vector3.Dot(bone.position - wallPoint, wallNormal);
        }

        return true;
    }

    /// <summary>
    /// 모델 높이 진단 (v6). 캡슐 발밑(pivotY) 기준으로 Hips와 발목 최저 높이를 구한다 (m).
    /// 서 있을 때 기준값은 대략 Hips 0.9~1.0, 발목 0.05~0.1.
    /// 이 값이 월런 중 커지면 모델이 캡슐보다 위로 떠 있는 것이다.
    /// </summary>
    public string BodyHeightLabel(float pivotY)
    {
        if (animator == null) return "높이 -";

        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        Transform footL = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        Transform footR = animator.GetBoneTransform(HumanBodyBones.RightFoot);

        if (hips == null || footL == null || footR == null) return "높이 -";

        float footMin = Mathf.Min(footL.position.y, footR.position.y);

        return $"높이 Hips {hips.position.y - pivotY:F2} | 발목최저 {footMin - pivotY:F2} | 기울임 {wallRunTiltCurrent:F1}°";
    }

    // 진단 로그용 현재 Wall Run 구간 표시 (전환 중이면 -> 뒤에 도착 구간)
    public string WallRunLabel()
    {
        if (animator == null) return "-";

        string current = IsInWallRunStart() ? "Start"
            : IsInWallRunLoop() ? "Loop"
            : IsInWallRunEnd() ? "End"
            : "Other";

        if (!animator.IsInTransition(0)) return current;

        string next = IsNextState("WallRun_Left_Start") || IsNextState("WallRun_Right_Start") ? "Start"
            : IsNextState("WallRun_Left_Loop") || IsNextState("WallRun_Right_Loop") ? "Loop"
            : IsNextState("WallRun_Left_End") || IsNextState("WallRun_Right_End") ? "End"
            : "Other";

        return $"{current}->{next}";
    }

    private bool IsCurrentState(string stateName)
    {
        return animator != null &&
               animator.GetCurrentAnimatorStateInfo(0).IsName(stateName);
    }

    private bool IsNextState(string stateName)
    {
        return animator != null &&
               animator.IsInTransition(0) &&
               animator.GetNextAnimatorStateInfo(0).IsName(stateName);
    }

    public float SlideStartPlaybackSpeed => slideStartPlaybackSpeed;

    // Slide 상태가 매 프레임 호출한다. 지면 법선에 맞춰 몸을 기울이도록 요청한다.
    public void SetSlideTilt(Vector3 groundNormal)
    {
        slideTiltActive = true;
        slideTiltNormal = groundNormal;
    }

    // Slide 종료 시 호출. 기울기는 slideTiltResponse 속도로 부드럽게 0으로 돌아간다.
    public void ClearSlideTilt()
    {
        slideTiltActive = false;
    }

    /// <summary>
    /// 월런 중 몸을 벽 쪽으로 기울인다. 매 프레임 호출한다.
    /// towardWall : 벽 쪽 수평 방향 (벽 법선의 반대), pivotWorld : 기울임 중심(벽 면 위 발 높이), degrees : 목표 각도
    /// </summary>
    public void SetWallRunTilt(Vector3 towardWall, Vector3 pivotWorld, float degrees)
    {
        towardWall.y = 0f;

        if (towardWall.sqrMagnitude > 0.0001f)
            wallRunTiltDirection = towardWall.normalized;

        wallRunTiltPivot = pivotWorld;
        wallRunTiltTarget = Mathf.Max(0f, degrees);
    }

    // 기울임을 끈다. WallRunTiltResponse 속도로 부드럽게 0으로 돌아간다.
    public void ClearWallRunTilt()
    {
        wallRunTiltTarget = 0f;
    }

    /// <summary>
    /// 월런 중 벽 쪽 손을 벽 면 가까이 끌어당긴다. 매 프레임 호출한다. active가 false면 가중치가 0으로 돌아간다.
    /// wallPoint, wallNormal : 벽 면 위의 점과 법선(플레이어 쪽), handDepth : 손뼈(손목)와 벽 면 사이 목표 거리(m)
    /// </summary>
    public void SetWallRunHandIK(bool rightHand, Vector3 wallPoint, Vector3 wallNormal, float handDepth, bool active)
    {
        wallRunHandRight = rightHand;
        wallRunHandWallPoint = wallPoint;
        wallRunHandWallNormal = wallNormal.sqrMagnitude > 0.0001f ? wallNormal.normalized : wallRunHandWallNormal;
        wallRunHandDepth = handDepth;
        wallRunHandActive = active;
    }

    public void ClearWallRunHandIK()
    {
        wallRunHandActive = false;
    }

    // 지금 적용 중인 월런 기울임 회전 (LateUpdate의 ApplyWallRunTilt와 같은 값)
    private Quaternion GetWallRunTiltRotation()
    {
        if (wallRunTiltCurrent < 0.05f) return Quaternion.identity;

        Vector3 tiltedUp = Vector3.Slerp(Vector3.up, wallRunTiltDirection, wallRunTiltCurrent / 90f);
        return Quaternion.FromToRotation(Vector3.up, tiltedUp);
    }

    // IK는 LateUpdate의 기울임보다 먼저 적용된다. 기울임이 손을 벽 쪽으로 더 옮기므로,
    // "기울임 이후의 손 위치"를 먼저 구해서 벽 면 목표 거리로 맞추고, 그 위치를 기울임 이전 좌표로 되돌려 목표로 준다.
    private void OnAnimatorIK(int layerIndex)
    {
        if (animator == null || layerIndex != 0) return;

        float targetWeight = wallRunHandActive ? 1f : 0f;
        float t = 1f - Mathf.Exp(-WallRunHandIKResponse * Time.deltaTime);
        wallRunHandWeight = Mathf.Lerp(wallRunHandWeight, targetWeight, t);

        if (wallRunHandWeight < 0.005f)
        {
            wallRunHandWeight = 0f;
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
            return;
        }

        AvatarIKGoal goal = wallRunHandRight ? AvatarIKGoal.RightHand : AvatarIKGoal.LeftHand;
        AvatarIKGoal other = wallRunHandRight ? AvatarIKGoal.LeftHand : AvatarIKGoal.RightHand;

        Vector3 hand = animator.GetIKPosition(goal);
        Quaternion q = GetWallRunTiltRotation();
        Vector3 pivot = wallRunTiltPivot;

        // 기울임 이후 예상 위치와 벽 면까지의 거리 (양수 = 벽 바깥)
        Vector3 afterTilt = pivot + q * (hand - pivot);
        float depth = Vector3.Dot(afterTilt - wallRunHandWallPoint, wallRunHandWallNormal);

        // 목표 거리보다 멀 때만 당긴다 (최대 0.3m). 이미 가까우면 건드리지 않는다.
        float pull = Mathf.Clamp(depth - wallRunHandDepth, 0f, 0.3f);
        Vector3 desiredAfterTilt = afterTilt - wallRunHandWallNormal * pull;

        Vector3 goalPosition = pivot + Quaternion.Inverse(q) * (desiredAfterTilt - pivot);

        animator.SetIKPosition(goal, goalPosition);
        animator.SetIKPositionWeight(goal, wallRunHandWeight);
        animator.SetIKPositionWeight(other, 0f);
    }

    // 애니메이션이 적용된 뒤(LateUpdate)에 Hips를 루트 위치를 중심으로 회전시킨다.
    // 캐릭터 루트(Transform)와 루트모션, CharacterController에는 영향을 주지 않는다.
    private void LateUpdate()
    {
        if (animator == null) return;

        Quaternion target = Quaternion.identity;

        if (slideTiltActive)
        {
            target = Quaternion.Slerp(
                Quaternion.identity,
                Quaternion.FromToRotation(Vector3.up, slideTiltNormal),
                slideTiltAmount);
        }

        // 기울기가 줄어드는 중이면(평지로 나가는 중) 더 빠른 속도를 쓴다
        bool releasing = Quaternion.Angle(target, Quaternion.identity) < Quaternion.Angle(slideTilt, Quaternion.identity);
        float response = releasing ? slideTiltReleaseResponse : slideTiltResponse;
        float t = 1f - Mathf.Exp(-response * Time.deltaTime);
        slideTilt = Quaternion.Slerp(slideTilt, target, t);

        // 거의 기울지 않았으면 Hips는 건드리지 않는다
        bool tilted = Quaternion.Angle(slideTilt, Quaternion.identity) >= 0.05f;

        if (hipsBone == null)
            hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);

        if (tilted && hipsBone != null)
        {
            Vector3 pivot = transform.position;
            hipsBone.position = pivot + slideTilt * (hipsBone.position - pivot);
            hipsBone.rotation = slideTilt * hipsBone.rotation;

            // 경사에서 캡슐이 지면 위로 뜨는 만큼 법선 반대 방향으로 누른다 (기울기에 비례, 평지 0)
            float tiltAngle = Quaternion.Angle(slideTilt, Quaternion.identity);
            float sink = slideTiltSinkPer30Deg * (tiltAngle / 30f);
            hipsBone.position -= (slideTilt * Vector3.up) * sink;
        }

        ApplyWallRunTilt();
    }

    private void ApplyWallRunTilt()
    {
        float t = 1f - Mathf.Exp(-WallRunTiltResponse * Time.deltaTime);
        wallRunTiltCurrent = Mathf.Lerp(wallRunTiltCurrent, wallRunTiltTarget, t);

        if (wallRunTiltCurrent < 0.05f) return;

        if (hipsBone == null)
            hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);

        if (hipsBone == null) return;

        // 위쪽 방향을 벽 쪽으로 wallRunTiltCurrent도 눕힌 회전
        Quaternion q = GetWallRunTiltRotation();

        hipsBone.position = wallRunTiltPivot + q * (hipsBone.position - wallRunTiltPivot);
        hipsBone.rotation = q * hipsBone.rotation;
    }

    public bool IsInSlideStart()
    {
        return animator.GetCurrentAnimatorStateInfo(0).IsName("Slide_Start");
    }

    // Animator 전체 재생 속도. 루트모션 이동량(deltaPosition)도 같은 배율로 변한다.
    public void SetPlaybackSpeed(float value)
    {
        if (animator == null) return;

        animator.speed = value;
    }

    public bool IsInSlideLoop()
    {
        return animator.GetCurrentAnimatorStateInfo(0).IsName("Slide_Loop");
    }

    public bool IsInSlideEnd()
    {
        return animator.GetCurrentAnimatorStateInfo(0).IsName("Slide_End");
    }

    // Slide_End 진행률. End 상태가 아니거나 전환 중이면 0
    public float SlideEndNormalizedTime()
    {
        if (animator == null || animator.IsInTransition(0)) return 0f;

        AnimatorStateInfo s = animator.GetCurrentAnimatorStateInfo(0);

        return s.IsName("Slide_End") ? s.normalizedTime : 0f;
    }

    // 지정한 Animator State의 애니메이션 재생 완료 여부 확인
    // State 전환 중이거나 해당 State가 아니면 false 반환
    // 반복 재생하지 않는 단일 점프 클립에서 사용
    public bool IsMotionComplete(string stateName)
    {
        if (animator == null)
        {
            return false;
        }

        if (animator.IsInTransition(0))
        {
            return false;
        }

        AnimatorStateInfo stateInfo =
            animator.GetCurrentAnimatorStateInfo(0);

        return stateInfo.IsName(stateName) &&
               stateInfo.normalizedTime >= 1f;
    }

    public void SetYSpeed(float value)
    {
        if (animator == null) return;

        animator.SetFloat(YSpeedHash, value);
    }

    public void SetGrounded(bool value)
    {
        if (animator == null) return;

        animator.SetBool(IsGroundedHash, value);
    }

    public void SetAirborne(bool value)
    {
        if (animator == null) return;

        animator.SetBool(IsAirborneHash, value);
    }

    public void SetLanding(bool value)
    {
        if (animator == null) return;

        animator.SetBool(IsLandingHash, value);
    }

    public void SetMoveInput(bool value)
    {
        if (animator == null) return;

        animator.SetBool(HasMoveInputHash, value);
    }

    public void TriggerIdleJump()
    {
        if (animator == null) return;

        animator.SetTrigger(IdleJumpTrigger);
    }

    private bool IsAnimationReady()
    {
        return animator != null
            && characterController != null
            && groundDetector != null
            && jumpController != null
            && movementController != null;
    }

    // Animation Event 수신용. 클립 Events에 이 이름으로 등록한다.
    // Mantle, Slide 등에서도 같은 이름을 재사용한다.
    public void OnParkourExitWindow()
    {
        ParkourExitWindowOpened = true;
    }

    public void ResetParkourExitWindow()
    {
        ParkourExitWindowOpened = false;
    }
}