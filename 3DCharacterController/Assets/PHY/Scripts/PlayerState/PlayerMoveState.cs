using UnityEngine;

public class PlayerMoveState : PlayerBaseState
{
    // 슬라이드 시작 최소 속도
    private const float SlideMinSpeed = 4f;

    // 이 값보다 가파른 오르막 방향으로는 슬라이드를 시작할 수 없다 (sin 값, 0.1 = 약 5.7도)
    private const float SlideMaxUphillSlope = 0.1f;

    // 앞쪽 몇 m 지점의 지면이 오르막인지 본다 (슬라이드 Start가 약 2.8m 이동하므로 그 안쪽을 확인)
    private static readonly float[] SlideAheadCheckDistances = { 1f, 2f, 3f };

    // 이 값 이상으로 입력 방향이 내리막이면 Shift 없이 자동으로 슬라이드를 시작한다 (sin 25도 = 약 0.4226)
    private static readonly float AutoSlideMinSlope = Mathf.Sin(25f * Mathf.Deg2Rad);

    public PlayerMoveState(
        PlayerController _playerController,
        PlayerStateMachine _playerStateMachine)
        : base(_playerController, _playerStateMachine)
    {
    }

    public override void Enter()
    {
        playerController.PlayerAnimationController.SetAirborne(false);
        playerController.PlayerAnimationController.SetLanding(false);
        playerController.PlayerAnimationController.SetMoveInput(true);
        playerController.PlayerAnimationController.SetMotion(PlayerMotion.Locomotion);

        playerController.InputHandler.ResetSlideInput();

        Debug.Log("move enter");
    }

    public override void Update()
    {
        if (playerController.ShouldStartFalling)
        {
            playerStateMachine.ChangeState(new PlayerFallState(playerController, playerStateMachine, false));
            return;
        }

        if (TryStartSlide()) return;

        bool canJump =
            playerController.InputHandler.JumpPressed &&
            playerController.GroundDetector.IsGrounded &&
            playerController.GroundDetector.IsWalkableSlope;

        if (canJump)
        {
            playerController.InputHandler.ResetJumpInput();

            // 파쿠르 우선 시도, 실패하면 일반 점프
            if (TryStartParkour())
                return;

            Debug.Log("move -> jump 전이");

            playerStateMachine.ChangeState(
                new PlayerJumpState(
                    playerController,
                    playerStateMachine,
                    false));
            return;
        }

        if (TryStartAutoSlide()) return;

        if (playerController.InputHandler.Movement.sqrMagnitude <= 0.01f)
        {
            playerStateMachine.ChangeState(
                new PlayerIdleState(
                    playerController,
                    playerStateMachine));
            return;
        }
    }

    private bool TryStartSlide()
    {
        InputHandler input = playerController.InputHandler;

        if (!input.SlideStarted)
            return false;

        // 한 번 누른 입력은 성공/실패와 상관없이 소비한다
        input.ResetSlideInput();

        bool hasMoveInput = input.Movement.sqrMagnitude > 0.01f;

        bool grounded =
            playerController.GroundDetector.IsGrounded &&
            playerController.GroundDetector.IsWalkableSlope;

        float speed = playerController.MovementController.CurrentHorizontalSpeed;

        if (!hasMoveInput || !grounded ||
            playerController.JumpController.IsJumping ||
            speed < SlideMinSpeed)
        {
            return false;
        }

        if (IsFacingUphill())
            return false;

        playerStateMachine.ChangeState(
            new PlayerSlideState(
                playerController,
                playerStateMachine));

        return true;
    }

    /// <summary>
    /// 25도 이상 내리막이면 Shift 없이 슬라이드를 시작한다.
    /// 조건: 이동 입력 있음, 접지, 속도가 SlideMinSpeed 이상, 입력 방향의 지면 경사가 AutoSlideMinSlope 이상 내리막.
    /// 이미 시작한 슬라이드가 5.7도(0.1) 이하가 되어야 끝나므로 시작(25도)과 종료(5.7도) 사이에 간격이 있어 번갈아 반복되지 않는다.
    /// </summary>
    private bool TryStartAutoSlide()
    {
        InputHandler input = playerController.InputHandler;
        GroundDetector gd = playerController.GroundDetector;

        if (input.Movement.sqrMagnitude <= 0.01f) return false;

        Vector3 dir = playerController.MovementController.GetMoveDirection(
            input.Movement,
            playerController.CameraTransform);

        if (dir.sqrMagnitude < 0.01f) return false;

        float speed = playerController.MovementController.CurrentHorizontalSpeed;
        bool jumping = playerController.JumpController.IsJumping;

        // 입력 방향이 내리막일수록 +. 방향과 지면 법선의 내적이 sin(경사각)이다.
        float slope = gd.HasGroundHit ? Vector3.Dot(dir, gd.GroundNormal) : 0f;

        bool ok =
            gd.IsGrounded &&
            gd.IsWalkableSlope &&
            !jumping &&
            speed >= SlideMinSpeed &&
            slope >= AutoSlideMinSlope;

        if (!ok) return false;

        // 시작한 프레임의 Shift 입력이 남아 있으면 소비한다
        input.ResetSlideInput();

        playerStateMachine.ChangeState(
            new PlayerSlideState(
                playerController,
                playerStateMachine));

        return true;
    }

    /// <summary>
    /// 이동 입력 방향이 오르막인가. 슬라이드는 입력 방향으로 나가므로 그 방향 기준으로 본다.
    ///  1) 발밑 지면: 법선과 이동 방향의 내적이 음수이면 오르막이다.
    ///  2) 앞쪽 지면: 경사로가 바닥을 뚫고 비스듬히 박혀 있으면 경계에서는 발밑이 평지라 1)로는 못 잡는다.
    ///     그래서 앞쪽 몇 지점의 지면 법선도 확인한다. (낮은 천장 오브젝트 윗면 같은 평평한 곳은 막지 않는다)
    /// </summary>
    private bool IsFacingUphill()
    {
        GroundDetector gd = playerController.GroundDetector;

        Vector3 dir = playerController.MovementController.GetMoveDirection(
            playerController.InputHandler.Movement,
            playerController.CameraTransform);

        if (dir.sqrMagnitude < 0.01f)
            return false;

        if (gd.HasGroundHit && gd.IsWalkableSlope &&
            Vector3.Dot(dir, gd.GroundNormal) < -SlideMaxUphillSlope)
            return true;

        for (int i = 0; i < SlideAheadCheckDistances.Length; i++)
        {
            if (gd.IsUphillAhead(dir, SlideAheadCheckDistances[i], SlideMaxUphillSlope))
                return true;
        }

        return false;
    }

    private bool TryStartParkour()
    {
        ParkourController parkour = playerController.ParkourController;

        return parkour != null &&
               parkour.TryStartParkour(
                   playerController,
                   playerStateMachine,
                   "Move");
    }

    public override void Exit()
    {
        Debug.Log("move exit");
    }
}