using UnityEngine;
/// <summary>
/// 플레이어의 현재 상태를 보관하고 상태 전환 흐름을 관리하는 상태 머신
/// 각 상태의 전환 조건 판단은 State에서 처리함
/// StateMachine은 Exit → Enter 순서의 전환 처리만 담당
/// </summary>
public class PlayerStateMachine : MonoBehaviour
{
    /// <summary>
    /// 현재 실행 중인 플레이어 상태
    /// </summary>
    public PlayerBaseState CurrentState { get; private set; }

    /// <summary>
    /// 재사용하는 Idle 상태. 상태 전환마다 new로 만들지 않고 이 인스턴스를 쓴다. (GC 최적화 A 단계)
    /// 인스턴스 필드가 없어서 이전 값이 남지 않는다.
    /// </summary>
    public PlayerIdleState IdleState { get; private set; }

    /// <summary>
    /// 재사용하는 Move 상태. 인스턴스 필드가 없어서 이전 값이 남지 않는다.
    /// </summary>
    public PlayerMoveState MoveState { get; private set; }

    /// <summary>
    /// 재사용하는 이동 점프 상태 (usePreJump = false). Move에서 점프할 때와 Idle에서 이동 입력이 있을 때 쓴다.
    /// 필드는 모두 Enter에서 다시 초기화된다.
    /// </summary>
    public PlayerJumpState JumpState { get; private set; }

    /// <summary>
    /// 재사용하는 제자리 점프 상태 (usePreJump = true). Idle에서 이동 입력 없이 점프할 때 쓴다.
    /// </summary>
    public PlayerJumpState IdleJumpState { get; private set; }

    /// <summary>
    /// 재사용하는 Rolling 상태. 필드(rollingTimer, hasTouchedGround)는 Enter에서 다시 초기화된다.
    /// </summary>
    public PlayerRollingState RollingState { get; private set; }

    /// <summary>
    /// 재사용하는 Slide 상태. 필드는 Enter에서 다시 초기화하고,
    /// 캡슐 상태(capsuleLowered)는 Exit의 RestoreCapsule이 항상 false로 돌려놓는다.
    /// </summary>
    public PlayerSlideState SlideState { get; private set; }

    /// <summary>
    /// 재사용하는 일반 낙하 상태 (fromJump = false, fromWallRun = false).
    /// 필드(landingDone, fallTimer, rollDecisionLogged)는 Enter에서 다시 초기화된다.
    /// </summary>
    public PlayerFallState FallState { get; private set; }

    /// <summary>
    /// 재사용하는 월런 후 낙하 상태 (fromWallRun = true).
    /// End 시작 높이는 전환 직전에 SetWallRunFallStartY로 넣는다.
    /// </summary>
    public PlayerFallState WallRunFallState { get; private set; }

    /// <summary>
    /// 재사용하는 Vault 상태. 장애물은 ParkourController가 전환 직전에 SetObstacle로 넣는다.
    /// </summary>
    public PlayerVaultState VaultState { get; private set; }

    /// <summary>
    /// 재사용하는 Mantle 상태. 장애물은 ParkourController가 전환 직전에 SetObstacle로 넣는다.
    /// </summary>
    public PlayerMantleState MantleState { get; private set; }

    /// <summary>
    /// 재사용하는 WallRun 상태. 시작 판정 결과(WallRunHit)는 WallRunDetector가 전환 직전에 SetStartHit으로 넣는다.
    /// </summary>
    public PlayerWallRunState WallRunState { get; private set; }

    /// <summary>
    /// 재사용 상태를 한 번만 만든다. PlayerController.Start가 첫 ChangeState 전에 호출한다.
    /// 이미 만들었으면 아무것도 하지 않는다.
    /// </summary>
    public void Init(PlayerController playerController)
    {
        if (IdleState != null) return;

        IdleState = new PlayerIdleState(playerController, this);
        MoveState = new PlayerMoveState(playerController, this);
        JumpState = new PlayerJumpState(playerController, this, false);
        IdleJumpState = new PlayerJumpState(playerController, this, true);
        RollingState = new PlayerRollingState(playerController, this);
        SlideState = new PlayerSlideState(playerController, this);
        FallState = new PlayerFallState(playerController, this, false);
        WallRunFallState = new PlayerFallState(playerController, this, false, true, 0f);
        VaultState = new PlayerVaultState(playerController, this, null);
        MantleState = new PlayerMantleState(playerController, this, null);
        WallRunState = new PlayerWallRunState(playerController, this, default);
    }

    /// <summary>
    /// 현재 상태를 종료하고 새 상태로 전환
    /// 같은 상태로의 반복 전환은 방지
    /// </summary>
    public void ChangeState(PlayerBaseState newState)
    {
        if (newState == null) return;

        // 같은 상태로 반복 전환되는 것을 방지
        // Enter / Exit가 매 프레임 다시 호출되는 문제를 막기 위한 방어 코드
        if (CurrentState != null && CurrentState.GetType() == newState.GetType())
        {
            return;
        }

        PLog.Log($"ChangeState: {CurrentState?.GetType().Name} -> {newState.GetType().Name}");

        CurrentState?.Exit();
        CurrentState = newState;
        CurrentState?.Enter();
    }

    /// <summary>
    /// 현재 상태의 Update 흐름 실행
    /// </summary>
    public void UpdateState()
    {
        CurrentState?.Update();
    }
}