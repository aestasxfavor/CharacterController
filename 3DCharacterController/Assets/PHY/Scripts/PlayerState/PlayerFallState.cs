using UnityEngine;

/// <summary>
/// 공중에서 하강 중인 상태
/// 낙하 및 실제 착지 판정을 처리한다.
/// 월런(Wall Run)에서 넘어온 경우에는 Run_Jump 모션을 쓰고,
/// End 시작 높이 기준 낙하가 하한 이상이면 착지 직전에 구르기(Rolling)로 전환한다.
/// 일반 낙하(월런이 아닌 경우)는 기존 동작 그대로다.
/// </summary>
public class PlayerFallState : PlayerBaseState
{
    // 진입 직후 이전 프레임 접지 정보 무시
    private const float LandCheckDelay = 0.05f;

    private const string LogTag = "[WallRun diag v12]";

    // 월런 후 구르기 기준(하한, 지면 거리)은 PlayerWallRunState.RollMinDrop / RollStartGroundDistance를 같이 쓴다.
    // End 클립 중에 이미 판정하는 쪽과 값을 한 곳에서 맞추기 위해서다.

    private bool landingDone;
    private float fallTimer;

    // 기존 생성자 호출과의 호환성을 위해 유지
    private readonly bool fromJump;

    // 월런에서 넘어왔는가, 그리고 월런 End 시작 높이 (캡슐 발밑 y)
    private readonly bool fromWallRun;
    // 재사용 인스턴스에서 전환 직전에 SetWallRunFallStartY로 바꾼다 (월런 낙하용에서만 쓴다)
    private float wallRunFallStartY;

    private bool rollDecisionLogged;

    // 기존 호출(3개 인자)은 그대로 동작한다.
    public PlayerFallState(
        PlayerController _playerController,
        PlayerStateMachine _playerStateMachine,
        bool _fromJump,
        bool _fromWallRun = false,
        float _wallRunFallStartY = 0f)
        : base(_playerController, _playerStateMachine)
    {
        fromJump = _fromJump;
        fromWallRun = _fromWallRun;
        wallRunFallStartY = _wallRunFallStartY;
    }

    /// <summary>
    /// 월런 End 시작 높이를 넣는다. PlayerWallRunState가 낙하로 넘기기 직전에 호출한다.
    /// </summary>
    public void SetWallRunFallStartY(float value)
    {
        wallRunFallStartY = value;
    }

    public override void Enter()
    {
        landingDone = false;
        fallTimer = 0f;
        rollDecisionLogged = false;

        playerController.PlayerAnimationController.SetLanding(false);
        playerController.PlayerAnimationController.SetAirborne(false);

        // 기존 InAir, Land 모션을 사용하지 않으므로
        // 낙하 중에는 임시로 Locomotion 유지
        // 월런에서 넘어온 경우에는 Run_Jump 모션을 쓴다 (Animator의 End -> Running Jump 전환)
        playerController.PlayerAnimationController.SetMotion(
            fromWallRun ? PlayerMotion.Run_Jump : PlayerMotion.Locomotion);

        // 기존 낙하 거리 측정 기능 유지
        // 월런에서 넘어온 경우 End 시작 높이부터 잰다
        playerController.HighFallDetector.StartFall(
            fromWallRun
                ? wallRunFallStartY
                : playerController.transform.position.y);

        if (fromWallRun)
        {
            PLog.Log(
                $"{LogTag} Fall 진입(월런) | End 시작 y {wallRunFallStartY:F2} | " +
                $"현재 y {playerController.transform.position.y:F2} | " +
                $"vy {playerController.JumpController.VerticalVelocity:F2}");
        }
    }

    public override void Update()
    {
        fallTimer += Time.deltaTime;

        // 낙하 거리 갱신
        playerController.HighFallDetector.UpdateFall(
            playerController.transform.position.y);

        if (fallTimer < LandCheckDelay)
        {
            return;
        }

        // CharacterController 이동 이후 실제 접지 여부 확인
        if (playerController.ControllerGroundedAfterMove)
        {
            Land();
            return;
        }

        // 월런에서 넘어왔으면 착지 직전에 구르기 여부를 판정한다
        if (fromWallRun && TryEnterRolling())
        {
            return;
        }

        // 공중 구간에서 벽 달리기(Wall Run) 진입을 시도한다 (컴포넌트가 없으면 건너뜀)
        WallRunDetector detector = playerController.WallRunDetector;

        if (detector != null)
        {
            detector.TryStartWallRun(playerController, playerStateMachine, "Fall");
        }
    }

    /// <summary>
    /// 월런 후 구르기 판정. 기존 PlayerJumpState.TryEnterRolling과 같은 방식으로,
    /// 착지 예정 지면이 RollStartGroundDistance 안으로 들어왔을 때 한 번 판정한다.
    /// 총 낙하 = (End 시작 높이 - 현재 높이) + 지면까지 남은 거리.
    /// </summary>
    private bool TryEnterRolling()
    {
        GroundDetector ground = playerController.GroundDetector;

        if (playerController.JumpController.VerticalVelocity >= 0f ||
            !ground.HasGroundHit ||
            ground.IsGrounded ||
            !ground.IsWalkableSlope ||
            ground.DistanceToGround > PlayerWallRunState.RollStartGroundDistance)
        {
            return false;
        }

        float currentY = playerController.transform.position.y;
        float totalDrop = (wallRunFallStartY - currentY) + ground.DistanceToGround;
        bool roll = totalDrop >= PlayerWallRunState.RollMinDrop;

        if (!rollDecisionLogged)
        {
            rollDecisionLogged = true;

            PLog.Log(
                $"{LogTag} 구르기 판정 | 총 낙하 {totalDrop:F2}m (하한 {PlayerWallRunState.RollMinDrop:F2}) | " +
                $"지면 거리 {ground.DistanceToGround:F2} | vy {playerController.JumpController.VerticalVelocity:F2} | " +
                $"결과 {(roll ? "구르기" : "일반 착지")}");
        }

        if (!roll) return false;

        playerController.HighFallDetector.ResetFall();

        playerStateMachine.ChangeState(
            playerStateMachine.RollingState);

        return true;
    }

    // 실제 착지 처리
    private void Land()
    {
        if (landingDone) return;

        landingDone = true;

        if (fromWallRun)
        {
            PLog.Log(
                $"{LogTag} 일반 착지(월런) | 낙하 {playerController.HighFallDetector.FallDistance:F2}m | " +
                $"vy {playerController.JumpController.VerticalVelocity:F2}");
        }

        // 낙하 거리 측정 결과 정리
        // 추후 FallingToRolling 적용 시 활용 예정
        playerController.HighFallDetector.GetResultAndReset();

        playerController.PlayerAnimationController.SetAirborne(false);
        playerController.PlayerAnimationController.SetLanding(false);

        ChangeToIdleOrMove();
    }

    // 이동 입력 여부에 따라 지상 상태 복귀
    private void ChangeToIdleOrMove()
    {
        if (playerController.InputHandler.Movement.sqrMagnitude > 0.01f)
        {
            playerStateMachine.ChangeState(
                playerStateMachine.MoveState);
        }
        else
        {
            playerStateMachine.ChangeState(
                playerStateMachine.IdleState);
        }
    }

    public override void Exit()
    {

    }
}