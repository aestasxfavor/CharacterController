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

        playerController.ApplyParkourRootMotion(animator.deltaPosition);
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