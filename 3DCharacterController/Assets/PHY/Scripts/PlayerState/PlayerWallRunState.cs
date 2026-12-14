using UnityEngine;

/// <summary>
/// Wall Run 상태 (2단계: Start / Loop / End 클립 연결).
///
/// 단계
///  Start : WallRun_*_Start 클립. 달리는 방향 이동은 루트모션, 벽과의 거리와 높이는 코드가 정한다.
///  Loop  : WallRun_*_Loop 클립(루트모션 없음). 코드가 벽을 따라 이동시킨다. 수직 이동 0 (중력 없음).
///  End   : WallRun_*_End 클립. 달리는 방향 이동은 루트모션, 중력은 일반 값으로 복귀한다.
///
/// 시작 : WallRunDetector가 공중에서 벽 접촉 조건을 만족하면 진입한다 (점프 키 불필요).
/// 종료 : Start / Loop 중 아래 조건이 되면 End 단계로 넘어가고, End 클립이 끝나면 상태를 나간다.
///        - 벽이 끝남 (Start, Loop 공통)
///        - 착지 (Start, Loop 공통)
///        - 이동 입력이 없음, 또는 입력이 벽 반대쪽 (Loop만)
///        - 속도가 ExitSpeed 아래로 떨어짐 (Loop만, LoopDeceleration으로 서서히 감속)
///        - 이동 막힘 (Loop만)
///        나간 뒤에는 지면이면 Move / Idle, 공중이면 Fall로 넘어간다.
///        공중으로 나가면 Fall은 Run_Jump 모션을 쓰고, End 시작 높이 기준 낙하가 하한 이상이면 구르기(Rolling)로 착지한다.
///        End 클립이 재생되는 동안 이미 지면이 가까워지면(낮은 낙하) End 안에서 바로 구르기로 넘어간다 (TryEnterRolling).
///
/// 루트모션은 달리는 방향 성분만 쓴다 (FilterRootMotion).
/// 클립의 옆 이동과 높이 변화는 버리고, 벽과의 거리와 높이는 코드가 정한다.
///
/// Animator 연결 조건
///  - State 이름: WallRun_Left_Start / Loop / End, WallRun_Right_Start / Loop / End
///  - 파라미터: MotionState(8 = Wall_Run), WallRight(Bool), WallRunHold(Bool)
///
/// Loop 중 점프 키는 무시한다.
/// </summary>
public class PlayerWallRunState : PlayerParkourState
{
    private const string LogTag = "[WallRun diag v12]";

    private enum Phase { Start, Loop, End }

    // 클립의 달리기 속도(m/s). 클립 하나가 약 0.6초에 4.08m를 간다.
    // Animator 재생 속도 = 달리는 속도 / 이 값 (발이 미끄러지지 않게 맞춘다)
    private const float ClipRunSpeed = 6.8f;
    private const float MinPlaybackSpeed = 0.6f;
    private const float MaxPlaybackSpeed = 1.6f;

    // 월런 중 캡슐 중심을 벽에서 띄워 유지하는 거리(m).
    // v4 로그: 0.21(캡슐이 벽에 닿는 거리)에서는 발끝이 벽 안 -0.19까지 들어갔다. 발이 벽 면에 닿아 보이는 값으로 정한다.
    // v8 로그: 12도 기울임 뒤 종아리가 -0.06까지 들어가서 0.38에서 0.46으로 올렸다 (기울임이 위쪽일수록 많이 움직이므로 종아리가 밀린다).
    // 클수록 발은 벽 밖으로 나오고 손은 벽에서 멀어진다. 튜닝 범위 0.33 ~ 0.40.
    private const float WallHoldDistance = 0.46f;

    // 목표 거리까지 벽 쪽으로 붙는 시간 상수(초)와 속도 제한 (m/s).
    // 목표 거리를 지나치면(벽에 너무 가까우면) 같은 방식으로 밀어낸다.
    private const float WallCloseTime = 0.25f;
    private const float MaxWallCloseSpeed = 4.0f;
    private const float MaxWallPushOutSpeed = 2.0f;

    // 벽 추적 레이를 감지 길이보다 이만큼 더 길게 쏜다 (m)
    private const float WallProbeExtra = 0.3f;

    // Loop 중 감속 (m/s^2), 이 속도 아래로 떨어지면 종료
    private const float LoopDeceleration = 0.3f;
    private const float ExitSpeed = 3.5f;

    // 벽 추적에 이 시간 이상 실패하면 벽이 끝난 것으로 본다 (초)
    private const float WallLostTime = 0.12f;

    // 입력 방향과 벽 법선(벽에서 멀어지는 쪽)의 내적이 이 값 이상이면 벽에서 떨어지려는 입력
    private const float AwayInputExit = 0.5f;

    // 의도한 이동량의 이 비율보다 적게 움직이는 상태가 StallTime 이상 이어지면 막힘 (Loop만)
    private const float StallRatio = 0.3f;
    private const float StallTime = 0.15f;

    // 달리는 방향으로 캐릭터를 돌리는 속도 (도/초)
    private const float TurnSpeed = 720f;

    // End 클립이 이 진행률 이상이면 끝난 것으로 본다 (Animator의 End -> Basic Exit Time과 맞춘다)
    private const float EndFinishNormalizedTime = 0.95f;

    // 안전장치: Animator 연결이 어긋나도 상태가 멈추지 않게 한다 (초)
    private const float StartPhaseMaxTime = 1.2f;
    private const float EndPhaseMaxTime = 2.0f;

    // 몸을 벽 쪽으로 기울이는 각도(도). 발이 닿는 벽 면 위 점을 중심으로 회전한다.
    // v6 로그: 벽 쪽 손 0.37 ~ 0.5m, 머리 0.46 ~ 0.54m 떨어져 있었다. 12도면 손 약 0.15, 머리 약 0.15 예상.
    // 튜닝 범위 8 ~ 18. 0이면 끈다.
    private const float WallLeanDegrees = 12f;

    // 기울임 중심의 높이 (캡슐 발밑 기준, 발목 높이)
    private const float WallLeanPivotHeight = 0.08f;

    // 벽과의 거리가 이 값(m) 이하일 때부터 기울임을 쓰고, 목표 거리(WallHoldDistance)에서 100% 가 된다
    private const float WallLeanStartDistance = 0.8f;

    // 벽 쪽 손(손목뼈)과 벽 면 사이 목표 거리(m). Loop 구간에서만 손 IK로 끌어당긴다.
    // v9 로그: 벽 쪽 손 0.18 ~ 0.23m. 손바닥 두께를 생각해 0.10 근처가 "거의 닿는" 값이다.
    // 손이 벽에 파묻혀 보이면 키우고(0.12 ~ 0.15), 아직 떠 보이면 줄인다(0.07). 음수 금지. 0이하면 IK를 끈다.
    private const float WallHandDepth = 0.10f;

    // 월런 후 구르기 기준 (튜닝 대상). const라서 파일을 교체하면 이 값으로 덮어쓰인다. PlayerFallState도 이 값을 같이 쓴다.
    // RollMinDrop : End 시작 높이에서 착지 지면까지 총 낙하가 이 값(m) 이상이면 구르기. 미만이면 일반 착지.
    // RollStartGroundDistance : 착지 예정 지면까지 이 거리(m) 이하가 되면 구르기를 시작한다 (PlayerJumpState와 같은 값).
    public const float RollMinDrop = 0.5f;
    public const float RollStartGroundDistance = 0.75f;

    private const float LogInterval = 0.25f;

    private WallRunDetector.WallRunHit startHit;

    private Phase phase;
    private Vector3 wallNormal;
    private Vector3 wallPoint;
    private Vector3 runDirection;
    private float wallDistance;
    private float speed;
    private float elapsed;
    private float endElapsed;
    private float wallLostTimer;
    private float stallTimer;
    private float nextLogTime;
    private Vector3 startPosition;

    // End 단계가 시작된 순간의 캡슐 발밑 높이. 공중으로 나갈 때 Fall에 넘겨 구르기 낙하 높이의 기준으로 쓴다.
    private float endStartY;
    private bool endSeen;
    private bool isFinishing;
    private bool rollDecisionLogged;

    // 진단 v4: 뼈별 벽 깊이 (양수 바깥, 음수 안쪽). Loop 구간 최솟값을 따로 모은다.
    private static readonly float[] boneDepth = new float[PlayerAnimationController.DiagBoneNames.Length];
    private static readonly float[] boneMinDepth = new float[PlayerAnimationController.DiagBoneNames.Length];
    private bool depthValid;

    // 이번 프레임에 달리는 방향 이동을 루트모션이 맡는가 (아니면 코드가 맡는다)
    private bool rootMotionDrives;

    public PlayerWallRunState(
        PlayerController _playerController,
        PlayerStateMachine _playerStateMachine,
        WallRunDetector.WallRunHit _startHit)
        : base(_playerController, _playerStateMachine)
    {
        startHit = _startHit;
    }

    /// <summary>
    /// 시작 판정 결과를 넣는다. WallRunDetector가 월런 전환 직전에 호출한다.
    /// 이 상태가 현재 상태가 아닐 때만 불러야 한다 (Jump / Fall에서만 시작하므로 지금 구조에서는 항상 그렇다).
    /// </summary>
    public void SetStartHit(WallRunDetector.WallRunHit hit)
    {
        startHit = hit;
    }

    // Animator가 Start / End 클립에 있을 때만 루트모션을 받는다 (Loop는 코드 이동)
    public override bool AcceptsRootMotion => rootMotionDrives;

    // 카메라 연출용: 벽이 오른쪽인가
    public bool IsWallOnRight => startHit.IsRight;

    // 카메라 연출용: Start/Loop 동안만 true. End에 들어가면 카메라 롤을 푼다
    public bool IsCameraRollActive => !isFinishing && phase != Phase.End;

    // 루트모션은 달리는 방향 성분만 쓴다. 옆 이동과 높이 변화는 버린다.
    public override Vector3 FilterRootMotion(Vector3 deltaPosition)
    {
        deltaPosition.y = 0f;

        float magnitude = deltaPosition.magnitude;

        if (magnitude < 0.0001f)
            return Vector3.zero;

        float sign = Vector3.Dot(deltaPosition, playerController.transform.forward) >= 0f ? 1f : -1f;

        return runDirection * (magnitude * sign);
    }

    public override void Enter()
    {
        isFinishing = false;
        phase = Phase.Start;
        rootMotionDrives = false;
        elapsed = 0f;
        endElapsed = 0f;
        wallLostTimer = 0f;
        stallTimer = 0f;
        endSeen = false;
        endStartY = 0f;
        rollDecisionLogged = false;
        nextLogTime = Time.time;

        wallNormal = startHit.Normal;
        wallPoint = startHit.Point;

        for (int i = 0; i < boneMinDepth.Length; i++) boneMinDepth[i] = float.MaxValue;
        depthValid = false;
        runDirection = startHit.RunDirection;
        wallDistance = startHit.Distance;
        speed = startHit.TangentSpeed;
        startPosition = playerController.transform.position;

        // 점프 중이던 상태를 정리한다. Start / Loop의 수직 이동은 0이다.
        playerController.JumpController.ResetVerticalForParkour(0f);
        playerController.InputHandler.ResetJumpInput();

        PlayerAnimationController anim = playerController.PlayerAnimationController;

        anim.SetWallRight(startHit.IsRight);
        anim.SetWallRunHold(true);
        anim.SetMotion(PlayerMotion.Wall_Run);

        // 상태 전환 첫 프레임의 루트모션 1회를 버린다
        anim.SkipNextRootMotion = true;

        PLog.Log(
            $"{LogTag} Enter | 벽 {(startHit.IsRight ? "오른쪽" : "왼쪽")} | " +
            $"normal {wallNormal} | runDir {runDirection} | " +
            $"speed {speed:F2} | y {startPosition.y:F2} | " +
            anim.BodyHeightLabel(startPosition.y));
    }

    public override void Update()
    {
        if (isFinishing) return;

        PlayerAnimationController anim = playerController.PlayerAnimationController;
        float dt = Time.deltaTime;

        // Loop 중 점프 키는 무시한다 (남은 입력이 착지 후 점프로 새지 않게 매 프레임 비운다)
        playerController.InputHandler.ResetJumpInput();

        elapsed += dt;

        UpdatePhaseFromAnimator(anim);

        rootMotionDrives =
            (phase == Phase.Start && anim.IsInWallRunStart()) ||
            (phase == Phase.End && anim.IsInWallRunEnd());

        // 재생 속도를 달리는 속도에 맞춘다 (발 미끄러짐 방지, 루트모션 이동 속도도 같이 맞춰진다)
        anim.SetPlaybackSpeed(Mathf.Clamp(speed / ClipRunSpeed, MinPlaybackSpeed, MaxPlaybackSpeed));

        RotateToRunDirection(dt);

        if (phase == Phase.End)
        {
            UpdateEnd(anim, dt);
            return;
        }

        UpdateStartOrLoop(anim, dt);
    }

    // ---------- 단계 ----------

    private void UpdatePhaseFromAnimator(PlayerAnimationController anim)
    {
        if (phase != Phase.Start) return;

        if (anim.IsInWallRunLoop())
        {
            SetPhase(Phase.Loop, "Animator가 Loop에 진입");
        }
        else if (elapsed >= StartPhaseMaxTime)
        {
            Debug.LogWarning(
                $"{LogTag} Start가 {StartPhaseMaxTime:F1}초가 지나도 Loop로 넘어가지 않아 Loop로 간주합니다. " +
                $"Animator의 State 이름과 Transition을 확인하세요.");

            SetPhase(Phase.Loop, "Start 시간 초과");
        }
    }

    private void SetPhase(Phase next, string why)
    {
        PLog.Log($"{LogTag} Phase {phase} -> {next} | t {elapsed:F2} | {why}");
        phase = next;
    }

    // ---------- Start / Loop ----------

    private void UpdateStartOrLoop(PlayerAnimationController anim, float dt)
    {
        // 벽 추적 (벽이 휘어 있으면 법선과 달리는 방향을 따라간다)
        if (TrackWall())
            wallLostTimer = 0f;
        else
            wallLostTimer += dt;

        string exitReason = GetExitReason();

        if (exitReason != null)
        {
            BeginEnd(exitReason);
            return;
        }

        // Loop에서만 감속한다
        if (phase == Phase.Loop)
        {
            speed = Mathf.Max(0f, speed - LoopDeceleration * dt);
        }

        UpdateWallLean(anim);
        UpdateWallHand(anim);

        SampleBoneDepths(anim);

        // 이동: 달리는 방향은 루트모션이 맡을 때는 0, 아니면 코드가 이동시킨다
        // 벽 쪽 이동은 목표 거리(WallHoldDistance)를 따라간다. 도달하면 0, 너무 가까우면 음수(밀어냄)
        float gap = wallDistance - WallHoldDistance;
        float lateralSpeed = Mathf.Clamp(gap / WallCloseTime, -MaxWallPushOutSpeed, MaxWallCloseSpeed);
        float forwardSpeed = rootMotionDrives ? 0f : speed;

        Vector3 velocity = runDirection * forwardSpeed + (-wallNormal) * lateralSpeed;
        Vector3 before = playerController.transform.position;

        playerController.ApplyParkourRootMotion(velocity * dt);

        // 막힘 판정은 코드가 달리는 방향을 이동시키는 Loop에서만 본다
        float ratio = 1f;

        if (phase == Phase.Loop && !rootMotionDrives)
        {
            Vector3 moved = playerController.transform.position - before;
            moved.y = 0f;

            float intended = speed * dt;

            ratio = intended > 0.0001f
                ? Vector3.Dot(moved, runDirection) / intended
                : 1f;

            if (ratio < StallRatio)
                stallTimer += dt;
            else
                stallTimer = 0f;
        }
        else
        {
            stallTimer = 0f;
        }

        if (Time.time >= nextLogTime)
        {
            nextLogTime = Time.time + LogInterval;

            PLog.Log(
                $"{LogTag} {phase} | t {elapsed:F2} | anim {anim.WallRunLabel()} | " +
                $"drive {(rootMotionDrives ? "root" : "code")} | speed {speed:F2} | " +
                $"animSpeed {Mathf.Clamp(speed / ClipRunSpeed, MinPlaybackSpeed, MaxPlaybackSpeed):F2} | " +
                $"wallDist {wallDistance:F2} | moveRatio {ratio:F2} | " +
                $"y {playerController.transform.position.y:F2} | " +
                $"input {playerController.InputHandler.Movement} | " +
                $"grounded {playerController.GroundDetector.IsGrounded}");

            LogBoneDepths("현재");
        }

        if (stallTimer >= StallTime)
        {
            BeginEnd("이동 막힘");
        }
    }

    /// <summary>
    /// End 단계로 넘어갈 사유. 없으면 null.
    /// 입력과 속도 사유는 Loop에서만 본다 (Start는 한 번 시작하면 끝까지 간다).
    /// </summary>
    private string GetExitReason()
    {
        if (wallLostTimer >= WallLostTime)
            return "벽 끝";

        if (playerController.GroundDetector.IsGrounded)
            return "착지";

        if (phase != Phase.Loop)
            return null;

        Vector3 inputDir = playerController.MovementController.GetMoveDirection(
            playerController.InputHandler.Movement,
            playerController.CameraTransform);

        if (inputDir.sqrMagnitude < 0.01f)
            return "이동 입력 없음";

        if (Vector3.Dot(inputDir, wallNormal) >= AwayInputExit)
            return "입력이 벽 반대쪽";

        if (speed < ExitSpeed)
            return "속도 저하";

        return null;
    }

    private void BeginEnd(string reason)
    {
        PLog.Log(
            $"{LogTag} End 시작 | 사유: {reason} | 이전 단계 {phase} | t {elapsed:F2} | " +
            $"speed {speed:F2} | y {playerController.transform.position.y:F2}");

        LogBoneDepths("현재(End 직전)");
        LogBoneMinDepths();

        phase = Phase.End;
        endElapsed = 0f;
        endSeen = false;
        endStartY = playerController.transform.position.y;

        // End 동안 기울임과 손 IK를 푼다
        playerController.PlayerAnimationController.ClearWallRunTilt();
        playerController.PlayerAnimationController.ClearWallRunHandIK();

        // Animator가 Start / Loop에서 End로 넘어가게 한다
        playerController.PlayerAnimationController.SetWallRunHold(false);
    }

    // ---------- End ----------

    private void UpdateEnd(PlayerAnimationController anim, float dt)
    {
        endElapsed += dt;

        // 수직 이동: 일반 중력으로 복귀한다 (지면에 있으면 접지 유지)
        JumpController jump = playerController.JumpController;
        jump.UpdateVertical(playerController.ControllerGroundedAfterMove, dt);

        // 달리는 방향은 End 클립이 재생 중이면 루트모션, 아니면 코드가 맡는다
        float forwardSpeed = rootMotionDrives ? 0f : speed;

        Vector3 velocity = runDirection * forwardSpeed;
        velocity.y = jump.VerticalVelocity;

        playerController.ApplyParkourRootMotion(velocity * dt);

        // End 클립이 재생되는 동안에도 낙하가 진행되므로, 지면이 가까워졌으면 여기서 구르기를 판정한다
        if (TryEnterRolling())
            return;

        if (anim.IsEnteringOrInWallRunEnd())
            endSeen = true;

        float endTime = anim.WallRunEndNormalizedTime();

        bool clipDone =
            endSeen &&
            (endTime >= EndFinishNormalizedTime || !anim.IsEnteringOrInWallRunEnd());

        bool timeout = endElapsed >= EndPhaseMaxTime;

        if (Time.time >= nextLogTime)
        {
            nextLogTime = Time.time + LogInterval;

            PLog.Log(
                $"{LogTag} End | t {endElapsed:F2} | anim {anim.WallRunLabel()} | endTime {endTime:F2} | " +
                $"drive {(rootMotionDrives ? "root" : "code")} | vy {jump.VerticalVelocity:F2} | " +
                $"y {playerController.transform.position.y:F2} | " +
                $"{anim.BodyHeightLabel(playerController.transform.position.y)} | " +
                $"grounded {playerController.GroundDetector.IsGrounded}");
        }

        if (!clipDone && !timeout) return;

        if (timeout && !clipDone)
        {
            Debug.LogWarning(
                $"{LogTag} End 클립 완료를 확인하지 못해 {EndPhaseMaxTime:F1}초 후 종료합니다. " +
                $"Animator의 Loop -> End Transition(WallRunHold = false)을 확인하세요.");
        }

        Finish();
    }

    // ---------- 구르기 ----------

    /// <summary>
    /// End 단계 중 구르기 판정. PlayerJumpState.TryEnterRolling과 같은 조건으로,
    /// 착지 예정 지면이 RollStartGroundDistance 안으로 들어왔을 때 한 번 판정한다.
    /// 총 낙하 = (End 시작 높이 - 현재 높이) + 지면까지 남은 거리.
    /// </summary>
    private bool TryEnterRolling()
    {
        GroundDetector ground = playerController.GroundDetector;
        JumpController jump = playerController.JumpController;

        if (jump.VerticalVelocity >= 0f ||
            !ground.HasGroundHit ||
            ground.IsGrounded ||
            !ground.IsWalkableSlope ||
            ground.DistanceToGround > RollStartGroundDistance)
        {
            return false;
        }

        float currentY = playerController.transform.position.y;
        float totalDrop = (endStartY - currentY) + ground.DistanceToGround;
        bool roll = totalDrop >= RollMinDrop;

        if (!rollDecisionLogged)
        {
            rollDecisionLogged = true;

            PLog.Log(
                $"{LogTag} 구르기 판정(End 중) | 총 낙하 {totalDrop:F2}m (하한 {RollMinDrop:F2}) | " +
                $"지면 거리 {ground.DistanceToGround:F2} | vy {jump.VerticalVelocity:F2} | " +
                $"endTime {playerController.PlayerAnimationController.WallRunEndNormalizedTime():F2} | " +
                $"결과 {(roll ? "구르기" : "일반 착지")}");
        }

        if (!roll) return false;

        EnterRolling();
        return true;
    }

    // End 클립을 끊고 구르기로 넘어간다. Finish와 같은 정리를 하고 PlayerRollingState로 전환한다.
    private void EnterRolling()
    {
        isFinishing = true;

        PlayerAnimationController anim = playerController.PlayerAnimationController;

        anim.SetWallRunHold(false);
        anim.SetPlaybackSpeed(1f);

        // 달리던 속도를 구르기에 인계한다 (구르기는 이 수평 속도를 그대로 유지한다)
        playerController.MovementController.SetHorizontalVelocity(runDirection * speed);

        if (playerController.WallRunDetector != null)
        {
            playerController.WallRunDetector.StartCooldown();
        }

        PLog.Log(
            $"{LogTag} End 중 구르기 | t {elapsed:F2} | 속도 {speed:F2} | y {playerController.transform.position.y:F2} | " +
            $"End 시작 y {endStartY:F2}");

        // MotionState(FallingToRoll)는 PlayerRollingState.Enter가 설정한다
        playerStateMachine.ChangeState(
            playerStateMachine.RollingState);
    }

    // ---------- 종료 ----------

    private void Finish()
    {
        isFinishing = true;

        PlayerAnimationController anim = playerController.PlayerAnimationController;

        anim.SetWallRunHold(false);
        anim.SetPlaybackSpeed(1f);

        // MotionState를 되돌려야 Animator가 Basic에서 다시 Wall Run Start로 들어가지 않는다
        anim.SetMotion(PlayerMotion.Locomotion);

        // 종료 시 달리던 속도를 일반 이동에 인계한다 (수직 속도는 일반 중력이 이어받는다)
        playerController.MovementController.SetHorizontalVelocity(runDirection * speed);

        if (playerController.WallRunDetector != null)
        {
            playerController.WallRunDetector.StartCooldown();
        }

        Vector3 traveled = playerController.transform.position - startPosition;

        PLog.Log(
            $"{LogTag} Finish | t {elapsed:F2} | 이동 {traveled.magnitude:F2}m | " +
            $"종료 speed {speed:F2} | y {playerController.transform.position.y:F2} | " +
            $"End 시작 y {endStartY:F2} | End 중 낙하 {endStartY - playerController.transform.position.y:F2}m | " +
            $"{anim.BodyHeightLabel(playerController.transform.position.y)} | " +
            $"grounded {playerController.GroundDetector.IsGrounded}");

        GroundDetector ground = playerController.GroundDetector;

        if (ground.IsGrounded && ground.IsWalkableSlope)
        {
            playerController.ResetGroundedAfterParkour();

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

            return;
        }

        // 공중이면 Fall로 넘긴다. End 시작 높이를 넘겨서 End 동안 떨어진 거리도 낙하 높이에 넣는다.
        PlayerFallState wallRunFall = playerStateMachine.WallRunFallState;
        wallRunFall.SetWallRunFallStartY(endStartY);
        playerStateMachine.ChangeState(wallRunFall);
    }

    public override void Exit()
    {
        isFinishing = true;

        // 어떤 경로로 나가든 Animator 값을 원래대로 돌려 둔다
        PlayerAnimationController anim = playerController.PlayerAnimationController;

        anim.SetWallRunHold(false);
        anim.SetPlaybackSpeed(1f);
        anim.ClearWallRunTilt();
        anim.ClearWallRunHandIK();
    }

    // ---------- 진단 v4 (정리 때 삭제) ----------

    [System.Diagnostics.Conditional("PARKOUR_LOG")]
    private void SampleBoneDepths(PlayerAnimationController anim)
    {
        depthValid = anim.GetBoneWallDepths(wallPoint, wallNormal, boneDepth);

        if (!depthValid) return;

        // Start 첫 구간은 포즈가 아직 전환 중이라 Loop 때만 최솟값에 넣는다
        if (phase != Phase.Loop) return;

        for (int i = 0; i < boneDepth.Length; i++)
        {
            if (!float.IsNaN(boneDepth[i]) && boneDepth[i] < boneMinDepth[i])
                boneMinDepth[i] = boneDepth[i];
        }
    }

    private string FormatDepths(float[] values)
    {
        // 벽 쪽 팔다리를 앞에 오게 정렬해 읽기 쉽게 한다 (이름 뒤 * 표시)
        string wallSide = startHit.IsRight ? "R." : "L.";
        var sb = new System.Text.StringBuilder();

        for (int i = 0; i < values.Length; i++)
        {
            string name = PlayerAnimationController.DiagBoneNames[i];
            bool wallSideBone = name.StartsWith(wallSide);

            if (i > 0) sb.Append(" | ");

            sb.Append(name);
            if (wallSideBone) sb.Append('*');
            sb.Append(' ');
            sb.Append(values[i] == float.MaxValue || float.IsNaN(values[i])
                ? "-"
                : values[i].ToString("F2"));
        }

        return sb.ToString();
    }

    [System.Diagnostics.Conditional("PARKOUR_LOG")]
    private void LogBoneDepths(string label)
    {
        if (!depthValid) return;

        Vector3 pos = playerController.transform.position;
        float rootDepth = Vector3.Dot(pos - wallPoint, wallNormal);

        PLog.Log(
            $"{LogTag} 깊이 {label} | {phase} | anim {playerController.PlayerAnimationController.WallRunLabel()} | " +
            $"루트(캡슐 발밑)-벽 {rootDepth:F2} | " +
            $"{playerController.PlayerAnimationController.BodyHeightLabel(pos.y)} | {FormatDepths(boneDepth)}");
    }

    [System.Diagnostics.Conditional("PARKOUR_LOG")]
    private void LogBoneMinDepths()
    {
        bool any = false;

        for (int i = 0; i < boneMinDepth.Length; i++)
        {
            if (boneMinDepth[i] != float.MaxValue) any = true;
        }

        if (!any) return;

        PLog.Log($"{LogTag} 깊이 Loop 최솟값 (음수=벽 안) | {FormatDepths(boneMinDepth)}");
    }

    // ---------- 보조 ----------

    /// <summary>
    /// 몸을 벽 쪽으로 기울인다. 벽에 가까워질수록 각도가 커진다 (목표 거리에서 WallLeanDegrees).
    /// 중심은 벽 면 위 발목 높이라서 발은 벽에 둔 채 상체만 벽 쪽으로 기운다.
    /// </summary>
    private void UpdateWallLean(PlayerAnimationController anim)
    {
        if (WallLeanDegrees <= 0f)
        {
            anim.ClearWallRunTilt();
            return;
        }

        float closeness = Mathf.InverseLerp(WallLeanStartDistance, WallHoldDistance, wallDistance);

        Vector3 pos = playerController.transform.position;

        // 벽 면 위, 발목 높이의 점 (캡슐 중심에서 벽 쪽으로 wallDistance만큼)
        Vector3 pivot = pos - wallNormal * wallDistance + Vector3.up * WallLeanPivotHeight;

        anim.SetWallRunTilt(-wallNormal, pivot, WallLeanDegrees * closeness);
    }

    /// <summary>
    /// Loop 구간에서 벽 쪽 손을 벽 면 가까이 끌어당긴다 (손 IK). Start에서는 쓰지 않는다.
    /// </summary>
    private void UpdateWallHand(PlayerAnimationController anim)
    {
        bool active = WallHandDepth > 0f && phase == Phase.Loop;

        anim.SetWallRunHandIK(startHit.IsRight, wallPoint, wallNormal, WallHandDepth, active);
    }

    /// <summary>
    /// 현재 벽 방향으로 레이를 쏴서 벽 법선, 거리, 달리는 방향을 갱신한다.
    /// 벽을 찾지 못하면 false (값은 이전 것을 유지한다).
    /// </summary>
    private bool TrackWall()
    {
        WallRunDetector detector = playerController.WallRunDetector;

        if (detector == null) return false;

        Vector3 origin =
            playerController.transform.position + Vector3.up * detector.RayHeight;

        bool hitWall = Physics.Raycast(
            origin,
            -wallNormal,
            out RaycastHit hit,
            detector.RayLength + WallProbeExtra,
            detector.WallLayer,
            QueryTriggerInteraction.Ignore);

        if (!hitWall) return false;

        if (Mathf.Abs(hit.normal.y) > detector.MaxWallNormalY) return false;

        Vector3 normal = hit.normal;
        normal.y = 0f;

        if (normal.sqrMagnitude < 0.01f) return false;

        wallNormal = normal.normalized;
        wallDistance = hit.distance;
        wallPoint = hit.point;

        Vector3 projected = Vector3.ProjectOnPlane(runDirection, wallNormal);
        projected.y = 0f;

        if (projected.sqrMagnitude > 0.01f)
        {
            runDirection = projected.normalized;
        }

        return true;
    }

    private void RotateToRunDirection(float dt)
    {
        Quaternion targetRotation = Quaternion.LookRotation(runDirection, Vector3.up);

        playerController.transform.rotation = Quaternion.RotateTowards(
            playerController.transform.rotation,
            targetRotation,
            TurnSpeed * dt);
    }
}