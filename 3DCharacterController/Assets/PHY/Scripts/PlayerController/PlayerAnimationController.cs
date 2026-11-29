
using UnityEngine;

public class PlayerAnimationController : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private CharacterController characterController;
    [SerializeField] private GroundDetector groundDetector;
    [SerializeField] private JumpController jumpController;
    [SerializeField] private MovementController movementController;
    [SerializeField] private PlayerController playerController;     // 추가: Root Motion 전달 대상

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

    // 상태 전환 첫 프레임의 루트모션 1회를 버린다 (실제 로직, 제거 금지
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

        DiagOnAnimatorMove(animator.deltaPosition, SkipNextRootMotion); // [Slide diag v1]

        if (SkipNextRootMotion)
        {
            SkipNextRootMotion = false;
            RootMotionVelocity = Vector3.zero;
            return;
        }

        if (playerController == null || !playerController.IsParkourActive)
        {
            // 기존 Animator의 Root Motion 설정 유지
            if (animator.applyRootMotion)
            {
                animator.ApplyBuiltinRootMotion();
            }
            return;
        }

        playerController.ApplyParkourRootMotion(animator.deltaPosition);
    }

    private void UpdateMoveSpeed()
    {
        if (movementController.RunSpeed <= 0f)
        {
            SetSpeed(0f);
            return;
        }

        float normalizedSpeed = 
            movementController.CurrentHorizontalSpeed / movementController.RunSpeed;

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
        if(animator == null) return;

        animator.SetBool(SlideHoldHash, value);
    }

    public bool IsInSlideLoop()
    {
        return animator.GetCurrentAnimatorStateInfo(0).IsName("Slide_Loop");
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
       // Debug.Log("[Anim] ParkourExitWindow");
    }

    public void ResetParkourExitWindow()
    {
        ParkourExitWindowOpened = false;
    }

    // ===== [Slide diag v1] 진단 구역 시작 =====
    private const int DiagSegFrames = 2;

    private bool diagOn;
    private string diagSeg = "";
    private int diagSegFrame;
    private float diagStartTime;
    private Vector3 diagStartPos;

    public void DiagBegin()
    {
        diagOn = true;
        diagSeg = "";
        diagSegFrame = 0;
        diagStartTime = Time.time;
        diagStartPos = playerController != null
            ? playerController.transform.position
            : Vector3.zero;

        Debug.Log("[Slide] diag v1 begin");
    }

    public void DiagEnd()
    {
        if (!diagOn) return;

        diagOn = false;

        Debug.Log($"[Slide] diag v2 end t={Time.time - diagStartTime:F2}s dist={DiagDist():F2}m dy={DiagDy():F1}cm");
    }

    private float DiagDist()
    {
        if (playerController == null) return 0f;

        Vector3 d = playerController.transform.position - diagStartPos;
        d.y = 0f;
        return d.magnitude;
    }

    // 시작 위치 대비 높이 변화(cm)
    private float DiagDy()
    {
        if (playerController == null) return 0f;

        return (playerController.transform.position.y - diagStartPos.y) * 100f;
    }

    // Slide 종료 판정 시점의 접지 상태 (PlayerSlideState.FinishSlide에서 호출)
    public void DiagFinish(bool isGrounded)
    {
        if (!diagOn || playerController == null) return;

        GroundDetector gd = playerController.GroundDetector;
        CharacterController cc = playerController.CharacterController;

        Debug.Log(
            $"[Slide] diag v2 finish grounded={(isGrounded ? 1 : 0)} " +
            $"gd.grounded={(gd.IsGrounded ? 1 : 0)} walk={(gd.IsWalkableSlope ? 1 : 0)} hit={(gd.HasGroundHit ? 1 : 0)} " +
            $"gdist={gd.DistanceToGround:F3} slope={gd.SlopeAngle:F1} cc.grounded={(cc.isGrounded ? 1 : 0)} " +
            $"dy={DiagDy():F1}cm h={cc.height:F2} cy={cc.center.y:F2}");
    }
    private string DiagSegName()
    {
        AnimatorStateInfo s = animator.GetCurrentAnimatorStateInfo(0);

        if (s.IsName("Slide_Start")) return "Start";
        if (s.IsName("Slide_Loop")) return "Loop";
        if (s.IsName("Slide_End")) return "End";
        return "Other";
    }

    private void DiagOnAnimatorMove(Vector3 rawDelta, bool skipped)
    {
        if (!diagOn || playerController == null) return;

        string seg = DiagSegName();

        // 구간이 바뀔 때 시간, 누적 이동거리, 높이 변화 기록
        if (seg != diagSeg)
        {
            diagSeg = seg;
            diagSegFrame = 0;

            Debug.Log($"[Slide] diag v2 seg={seg} t={Time.time - diagStartTime:F2}s dist={DiagDist():F2}m dy={DiagDy():F1}cm");
        }

        // 각 구간의 첫 12프레임 루트모션 (Animator가 낸 원본 값, 버리기 전)
        if (diagSegFrame >= DiagSegFrames) return;

        diagSegFrame++;

        Transform t = playerController.transform;
        float fwd = Vector3.Dot(rawDelta, t.forward) * 100f;
        float side = Vector3.Dot(rawDelta, t.right) * 100f;
        float up = rawDelta.y * 100f;
        bool inTransition = animator.IsInTransition(0);

        Debug.Log(
            $"[Slide] diag v2 {seg} f{diagSegFrame} fwd={fwd:F1}cm side={side:F1}cm up={up:F1}cm " +
            $"dt={Time.deltaTime:F3} skip={(skipped ? 1 : 0)} tr={(inTransition ? 1 : 0)}");
    }
    // ===== [Slide diag v1] 진단 구역 끝 =====
}
