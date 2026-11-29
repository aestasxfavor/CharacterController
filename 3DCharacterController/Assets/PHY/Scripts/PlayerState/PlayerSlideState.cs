using UnityEngine;

/// <summary>
/// Slide 상태 (1차: 입력 -> Start -> Loop -> End 전환과 루트모션 확인용).
///
/// 흐름
///  - Enter  : MotionState = Slide, SlideHold 켜기, 첫 프레임 루트모션 1회 버림
///  - Update : Ctrl을 누르고 있으면 SlideHold 유지(Loop), 떼면 SlideHold 끔(End로 전환)
///             Start 도중에 떼면 Start가 끝난 뒤 Loop 없이 End로 간다.
///  - 종료   : 종료 이벤트 전 유지 / 이벤트 ~ 클립 끝은 이동 입력 시 Move / 클립 끝은 Idle 또는 Move
///             지면이 아니면 Fall (Vault, Mantle과 같은 규칙)
///
/// 2차: Loop 구간 코드 이동(완만한 감속) 추가
/// 이후 추가할 것: 캡슐 높이 변경, 천장 검사, Start/Loop 중 낙하 처리
/// </summary>
public class PlayerSlideState : PlayerParkourState
{
    // Animator의 End 상태 이름 (IsMotionComplete 판정용)
    private const string EndStateName = "Slide_End";

    // ===== Loop 이동 튜닝값 (테스트하면서 조정) =====
    // End 클립의 시작 속도가 약 4m/s라서, Loop 속도가 너무 느리면 End 진입 때 갑자기 빨라진다.
    private const float LoopStartSpeed = 4.0f;    // Loop 진입 속도 (m/s)
    private const float LoopDeceleration = 0.5f;  // 초당 감속량 (m/s^2)
    private const float LoopMinSpeed = 3.5f;      // 이 속도 아래로는 줄이지 않음 (m/s)

    private bool isFinishing;

    private bool wasInLoop;
    private bool loopBlocked;   // 벽에 막혀 멈춘 경우
    private float loopSpeed;
    private float loopDist;

    public PlayerSlideState(
        PlayerController _playerController,
        PlayerStateMachine _playerStateMachine)
        : base(_playerController, _playerStateMachine)
    {
    }

    public override void Enter()
    {
        isFinishing = false;
        wasInLoop = false;
        loopBlocked = false;
        loopSpeed = 0f;
        loopDist = 0f;

        PlayerAnimationController anim = playerController.PlayerAnimationController;

        anim.SetAirborne(false);
        anim.SetLanding(false);
        anim.ResetParkourExitWindow();

        anim.SetSlideHold(true);
        anim.SetMotion(PlayerMotion.Slide);

        // 상태 전환 첫 프레임의 루트모션 1회를 버린다 (Mantle에서 확인한 문제)
        anim.SkipNextRootMotion = true;

        anim.DiagBegin(); // [Slide diag v1]
    }

    public override void Update()
    {
        if (isFinishing) return;

        PlayerAnimationController anim = playerController.PlayerAnimationController;

        // Ctrl을 누르는 동안 Loop 유지, 떼면 End로
        anim.SetSlideHold(playerController.InputHandler.IsSlidePressed);

        UpdateLoopMovement(anim);

        if (!ShouldFinish(out bool hasMoveInput)) return;

        FinishSlide(hasMoveInput);
    }

    /// <summary>
    /// Slide_Loop 동안만 코드로 앞으로 이동한다 (Loop 클립의 루트모션은 0이다).
    /// Start와 End는 기존처럼 루트모션이 이동시킨다.
    /// </summary>
    private void UpdateLoopMovement(PlayerAnimationController anim)
    {
        bool inLoop = anim.IsInSlideLoop();

        if (inLoop && !wasInLoop)
        {
            loopSpeed = LoopStartSpeed;
            loopDist = 0f;
            loopBlocked = false;
        }
        else if (!inLoop && wasInLoop)
        {
            Debug.Log($"[Slide] loop move end dist={loopDist:F2}m speed={loopSpeed:F2} blocked={(loopBlocked ? 1 : 0)}");
        }

        wasInLoop = inLoop;

        if (!inLoop || loopBlocked) return;

        float dt = Time.deltaTime;

        loopSpeed = Mathf.Max(LoopMinSpeed, loopSpeed - LoopDeceleration * dt);

        Vector3 forward = playerController.transform.forward;
        forward.y = 0f;
        forward.Normalize();

        Vector3 move = forward * (loopSpeed * dt);

        CollisionFlags flags = playerController.CharacterController.Move(move);

        loopDist += move.magnitude;

        // 벽에 부딪히면 Loop 이동을 멈춘다 (Ctrl을 떼면 End로 간다)
        if ((flags & CollisionFlags.Sides) != 0)
        {
            loopBlocked = true;
            loopSpeed = 0f;
        }
    }

    /// <summary>
    /// 종료 판정 (Mantle과 같은 규칙).
    ///  - 종료 이벤트 전 : 입력과 상관없이 유지
    ///  - 종료 이벤트 ~ 클립 끝 : 이동 입력이 있을 때만 전환
    ///  - 클립 끝 : 입력과 상관없이 전환
    /// </summary>
    private bool ShouldFinish(out bool hasMoveInput)
    {
        PlayerAnimationController anim = playerController.PlayerAnimationController;

        bool windowOpened = anim.ParkourExitWindowOpened;
        bool clipComplete = anim.IsMotionComplete(EndStateName);

        hasMoveInput = playerController.InputHandler.Movement.sqrMagnitude > 0.01f;

        if (!windowOpened && !clipComplete)
            return false;

        if (!clipComplete && !hasMoveInput)
            return false;

        return true;
    }

    private void FinishSlide(bool hasMoveInput)
    {
        if (isFinishing) return;

        isFinishing = true;

        playerController.GroundDetector.CheckGround();

        bool isGrounded =
            playerController.GroundDetector.IsGrounded &&
            playerController.GroundDetector.IsWalkableSlope;

        playerController.PlayerAnimationController.DiagFinish(isGrounded); // [Slide diag v2]

        if (!isGrounded)
        {
            playerStateMachine.ChangeState(
                new PlayerFallState(
                    playerController,
                    playerStateMachine,
                    false));

            return;
        }

        playerController.ResetGroundedAfterParkour();

        if (hasMoveInput)
        {
            Vector3 rootVelocity =
                playerController.PlayerAnimationController.RootMotionVelocity;

            rootVelocity.y = 0f;

            Vector3 forward = playerController.transform.forward;
            forward.y = 0f;
            forward.Normalize();

            playerController.MovementController
                .SetHorizontalVelocity(forward * rootVelocity.magnitude);

            playerStateMachine.ChangeState(
                new PlayerMoveState(
                    playerController,
                    playerStateMachine));
        }
        else
        {
            playerController.MovementController
                .SetHorizontalVelocity(Vector3.zero);

            playerStateMachine.ChangeState(
                new PlayerIdleState(
                    playerController,
                    playerStateMachine));
        }
    }

    public override void Exit()
    {
        PlayerAnimationController anim = playerController.PlayerAnimationController;

        anim.SetSlideHold(false);
        anim.ResetParkourExitWindow();
        anim.SkipNextRootMotion = false;

        anim.DiagEnd(); // [Slide diag v1]
    }
}