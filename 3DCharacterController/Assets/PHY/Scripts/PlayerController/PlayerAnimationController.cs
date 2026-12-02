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