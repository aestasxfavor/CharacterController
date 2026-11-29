using UnityEngine;

public class PlayerMoveState : PlayerBaseState
{
    // 슬라이드 시작 최소 속도
    private const float SlideMinSpeed = 4f; 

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
            Debug.Log($"[Slide] diag v1 start 실패 input={hasMoveInput} grounded={grounded} speed={speed:F2}");
            return false;
        }

        Debug.Log($"[Slide] diag v1 start speed={speed:F2}");

        playerStateMachine.ChangeState(
            new PlayerSlideState(
                playerController,
                playerStateMachine));

        return true;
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