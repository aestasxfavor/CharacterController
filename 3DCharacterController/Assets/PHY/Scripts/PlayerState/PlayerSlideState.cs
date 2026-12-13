using UnityEngine;

/// <summary>
/// Slide 상태 (Start -> Loop -> End).
///
/// 흐름
///  - Enter  : 입력 방향으로 정렬, 캡슐 높이를 낮춤, MotionState = Slide, SlideHold 켜기, 첫 프레임 루트모션 1회 버림
///  - Update : Shift를 누르는 동안 Loop 유지, 떼면 End로 (천장 밑이면 일어설 수 있을 때까지 Loop 유지)
///             Loop 구간은 코드로 이동(감속 + 경사 가감속), 모든 구간에서 지면 붙이기
///             Start/Loop 중에 지면이 사라지면 속도를 유지한 채 Fall
///  - 종료   : End 이벤트(OnParkourExitWindow) 이후 이동 입력이 있으면 Move,
///             입력이 없으면 End 진행률이 NoInputExitNormalizedTime 이상일 때 Idle, 클립이 끝나면 입력과 상관없이 전환
///             End 종료 시 지면이 아니면 Fall
/// </summary>
public class PlayerSlideState : PlayerParkourState
{
    // Animator의 End 상태 이름 (IsMotionComplete 판정용)
    private const string EndStateName = "Slide_End";

    // ===== Loop 이동 튜닝값 (테스트하면서 조정) =====
    // End 클립의 시작 속도가 약 4.3m/s라서, Loop 속도가 그보다 많이 빠르면 End 진입 때 속도 차이가 보인다.
    private const float LoopStartSpeed = 8.0f;    // Loop 진입 속도 (m/s)
    private const float LoopMinSpeed = 3.5f;      // 이 속도 아래로는 줄이지 않음 (m/s)

    // ----- 평지 감속 / 자동 해제 -----
    // 평지에서는 마찰로 점점 느려지고, 속도가 LoopEndSpeed 이하가 되면 Shift를 누르고 있어도 End로 넘어간다.
    // LoopEndSpeed를 End 클립 속도(약 4.3)에 맞추면 End로 넘어갈 때 속도가 끊기지 않는다.
    private const float FlatDeceleration = 3.0f;      // 평지 감속량 (m/s^2)
    private const float ExcessSpeedDrag = 1.0f;       // LoopStartSpeed보다 빠를 때 추가 감속 (초당, 속도 초과분에 비례)
    private const float LoopEndSpeed = 4.3f;          // 이 속도 이하가 되면 자동 해제 (m/s)

    // ----- 내리막 -----
    // 내리막(경사 sin 값이 이 값을 넘는 곳)에서는 Shift를 떼도 평지가 나올 때까지 슬라이드를 유지한다.
    // 0.1 = 약 5.7도
    private const float DownhillForceSlope = 0.1f;
    private const float DownhillDeceleration = 0.5f;  // 내리막 중의 기본 마찰 (m/s^2)

    // ===== 경사 =====
    // 경사 가속 = SlopeAccelFactor * 중력 * sin(경사각). 내리막이면 +, 오르막이면 -
    private const float SlopeAccelFactor = 0.4f;
    private const float Gravity = 9.81f;
    private const float MaxLoopSpeed = 12f;       // Loop 최고 속도 (m/s)

    // 지면이 이 거리(m) 안에 있고 떠 있으면 매 프레임 지면에 붙인다 (내리막에서 떠오르는 것을 막음)
    private const float GroundSnapMaxDistance = 0.8f;
    private const float GroundSnapSkin = 0.02f;

    // 몸을 기울일 때 발 위치 앞쪽 지면도 본다. 경사 끝에서 발이 평지 아래로 들어가는 것을 막는다.
    private const float TiltLookAheadDistance = 0.7f;   // 진행 방향 앞쪽 거리(m)
    private const float TiltLookAheadRayUp = 0.6f;      // 발 높이 기준 레이 시작 높이(m)
    private const float TiltLookAheadRayLength = 1.6f;  // 레이 길이(m). 이보다 깊은 바닥은 무시한다

    // ===== 키를 떼면 바로 Idle =====
    // End가 이 진행률(0~1) 이상 재생됐을 때 이동 입력이 없으면 End를 끝까지 보지 않고 Idle로 넘어간다.
    // 0 = End 시작 즉시, 0.77 = 이벤트(20프레임) 부근, 1 = 끝까지 재생(예전 동작)
    private const float NoInputExitNormalizedTime = 0.3f;

    // ===== 지면 상실 =====
    // Start/Loop 중에 지면이 이 시간(초) 이상 없으면 슬라이드를 중단하고 Fall로 넘긴다.
    private const float LostGroundTime = 0.1f;
    private float lostGroundTime;

    // ===== 캡슐 / 천장 =====
    // Slide 중 캡슐 높이. 낮은 통로의 틈(바닥~천장 아래면)보다 충분히 작아야 한다.
    // 발 위치(캡슐 아래쪽 끝)는 그대로 두고 위쪽만 낮춘다.
    private const float SlideCapsuleHeight = 0.8f;

    // 일어서도 되는지 검사할 때, 지면과 닿지 않도록 캡슐 아래쪽에서 띄우는 높이 (m)
    private const float StandCheckLift = 0.3f;

    // End 클립이 앞으로 이동하는 거리(약 3.65m). 끝난 뒤 위치에서도 설 수 있는지 미리 본다.
    private const float EndTravelDistance = 3.7f;

    // 종료 시점에 천장에 막혀 일어서지 못할 때 앞으로 밀어내는 설정
    private const float StuckPushDelay = 0.5f;
    private const float StuckPushSpeed = 2.0f;

    private CharacterController cc;
    private float originalHeight;
    private Vector3 originalCenter;
    private bool capsuleLowered;
    private float stuckTime;
    // 상태 객체와 함께 매번 새로 만들지 않도록 모든 Slide가 공유한다.
    // 플레이어는 하나이고 호출 직후 결과를 모두 읽고 버리므로 공유해도 안전하다.
    // (프로파일링: Move→Slide 576 B 중 계산상 약 480 B가 이 두 배열이다)
    private static readonly Collider[] overlapBuffer = new Collider[8];
    private static readonly RaycastHit[] lookAheadHits = new RaycastHit[8];

    private bool isFinishing;

    private bool wasInLoop;
    private bool loopBlocked;   // 벽에 막혀 멈춘 경우
    private float stallTime;    // 의도한 이동량의 일부밖에 못 가고 있는 누적 시간
    private float loopSpeed;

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
        stuckTime = 0f;
        stallTime = 0f;
        lostGroundTime = 0f;

        AlignToInput();
        LowerCapsule();

        PlayerAnimationController anim = playerController.PlayerAnimationController;

        anim.SetAirborne(false);
        anim.SetLanding(false);
        anim.ResetParkourExitWindow();

        anim.SetSlideHold(true);
        anim.SetMotion(PlayerMotion.Slide);

        // 상태 전환 첫 프레임의 루트모션 1회를 버린다 (Mantle에서 확인한 문제)
        anim.SkipNextRootMotion = true;
    }

    public override void Update()
    {
        if (isFinishing) return;

        PlayerAnimationController anim = playerController.PlayerAnimationController;

        // Start 구간에서만 재생 속도를 올린다 (Loop·End와 Start→End 직행 시에는 1.0)
        anim.SetPlaybackSpeed(anim.IsInSlideStart() ? anim.SlideStartPlaybackSpeed : 1f);

        // 경사에서 몸이 지면에 묻히지 않도록 지면 법선에 맞춰 기울인다 (평지에서는 변화 없음)
        GroundDetector tiltGd = playerController.GroundDetector;
        Vector3 tiltNormal = tiltGd.HasGroundHit && tiltGd.IsWalkableSlope ? tiltGd.GroundNormal : Vector3.up;
        anim.SetSlideTilt(FlatterAheadNormal(tiltNormal));

        // Loop 유지 여부 결정
        //  1) Shift를 누르는 동안 유지, 떼면 End로
        //  2) 평지에서 속도가 LoopEndSpeed 이하가 되면 Shift를 누르고 있어도 End로 (자동 해제)
        //  3) 내리막에서는 Shift를 떼도 평지가 나올 때까지 유지
        //  3-1) 단, Loop 중 진행 방향이 오르막이면 Shift를 누르고 있어도 End로 (4번 천장 유지보다 먼저 계산)
        //  4) 지금 일어서면 천장에 걸리는 위치(또는 End가 끝날 위치)라면 Shift를 떼도 유지
        // (벽에 막혀 멈춘 경우에는 3, 4를 적용하지 않는다. 영원히 갇히는 것을 막기 위함)
        bool hold = playerController.InputHandler.IsSlidePressed;

        bool onDownhill = IsOnDownhill();

        // wasInLoop: Loop에 막 들어온 첫 프레임에는 loopSpeed가 아직 설정되기 전이라 제외한다
        if (hold && wasInLoop && anim.IsInSlideLoop() && !onDownhill && loopSpeed <= LoopEndSpeed)
            hold = false;

        // 오르막 해제: Loop 중 진행 방향이 오르막이면 Shift를 누르고 있어도 End로 보낸다.
        // wasInLoop 가드가 필요하다 (Loop 첫 프레임에는 loopSpeed가 아직 설정되기 전이다).
        // 오르막 경사면은 CanStandHereAndAfterEnd에서 '천장'으로 오판되어 hold를 다시 켜므로(로그로 확인),
        // 오르막 해제일 때는 아래의 천장 강제 유지를 적용하지 않는다.
        bool uphillRelease = wasInLoop && IsFacingUphillNow();
        if (uphillRelease)
            hold = false;

        if (!hold && !loopBlocked && !uphillRelease && (onDownhill || !CanStandHereAndAfterEnd()))
            hold = true;

        anim.SetSlideHold(hold);

        SnapToGround();

        if (CheckLostGround(anim)) return;

        UpdateLoopMovement(anim);

        if (!ShouldFinish(out bool hasMoveInput)) return;

        // 종료하려면 캡슐을 원래 높이로 돌려야 한다. 천장에 막혀 있으면 종료를 미룬다.
        if (!TryRestoreCapsule()) return;

        FinishSlide(hasMoveInput);
    }

    // ---------- 경사 ----------

    /// <summary>
    /// 지금 이동 방향 기준으로 오르막(DownhillForceSlope 이상)인가. 슬라이드 도중 오르막 해제에 사용한다.
    /// </summary>
    // 발 위치 앞쪽 지면 법선이 지금 발밑보다 평평하면 그쪽을 쓴다(미리 기울기를 풀기 위함).
    // 더 가파른 쪽으로는 미리 기울이지 않는다. 못 찾으면 현재 법선을 그대로 돌려준다.
    private Vector3 FlatterAheadNormal(Vector3 current)
    {
        Transform t = playerController.transform;

        Vector3 fwd = t.forward;
        fwd.y = 0f;

        if (fwd.sqrMagnitude < 0.0001f) return current;

        fwd.Normalize();

        Vector3 origin = t.position + fwd * TiltLookAheadDistance + Vector3.up * TiltLookAheadRayUp;

        int count = Physics.RaycastNonAlloc(
            origin, Vector3.down, lookAheadHits, TiltLookAheadRayLength, ~0, QueryTriggerInteraction.Ignore);

        float best = float.MaxValue;
        Vector3 aheadNormal = current;
        bool found = false;

        for (int i = 0; i < count; i++)
        {
            RaycastHit h = lookAheadHits[i];

            if (h.collider.transform.IsChildOf(t)) continue;

            if (h.distance < best)
            {
                best = h.distance;
                aheadNormal = h.normal;
                found = true;
            }
        }

        if (!found) return current;

        // 걸을 수 없는 급경사 면은 기울기 기준으로 쓰지 않는다
        if (Vector3.Angle(Vector3.up, aheadNormal) > 45f) return current;

        return Vector3.Angle(Vector3.up, aheadNormal) < Vector3.Angle(Vector3.up, current) ? aheadNormal : current;
    }

    private bool IsFacingUphillNow()
    {
        Vector3 forward = playerController.transform.forward;
        forward.y = 0f;
        forward.Normalize();

        return DownhillFactor(forward) < -DownhillForceSlope;
    }

    /// <summary>
    /// 지금 이동 방향 기준으로 내리막(DownhillForceSlope 이상)인가.
    /// </summary>
    private bool IsOnDownhill()
    {
        Vector3 forward = playerController.transform.forward;
        forward.y = 0f;
        forward.Normalize();

        return DownhillFactor(forward) > DownhillForceSlope;
    }

    /// <summary>
    /// 이동 방향 기준으로 얼마나 내리막인지 (= sin(경사각)). 내리막 +, 오르막 -, 평지 0.
    /// 지면 법선과 수평 이동 방향의 내적으로 구한다.
    /// </summary>
    private float DownhillFactor(Vector3 forward)
    {
        GroundDetector gd = playerController.GroundDetector;

        if (!gd.HasGroundHit || !gd.IsWalkableSlope)
            return 0f;

        return Vector3.Dot(forward, gd.GroundNormal);
    }

    /// <summary>
    /// 루트모션과 Loop 이동은 수평으로만 움직인다. 내리막에서는 그만큼 캐릭터가 지면에서 뜨므로
    /// 지면이 가까이 있으면 지면까지 내려 붙인다. (Start/Loop/End 모든 구간에서 적용)
    /// </summary>
    private void SnapToGround()
    {
        GroundDetector gd = playerController.GroundDetector;

        if (!gd.HasGroundHit || !gd.IsWalkableSlope) return;

        float dist = gd.DistanceToGround;

        if (dist <= GroundSnapSkin || dist > GroundSnapMaxDistance) return;

        playerController.CharacterController.Move(Vector3.down * (dist - GroundSnapSkin));
    }

    // ---------- 지면 상실 ----------

    /// <summary>
    /// Start/Loop 중에 지면이 사라졌는지(낭떠러지 등) 검사한다. 사라진 채 LostGroundTime이 지나면
    /// 현재 속도를 유지한 채 Fall로 넘긴다. End 구간은 FinishSlide가 지면을 확인하므로 제외한다.
    /// </summary>
    private bool CheckLostGround(PlayerAnimationController anim)
    {
        if (isFinishing) return false;

        if (anim.IsInSlideEnd())
        {
            lostGroundTime = 0f;
            return false;
        }

        GroundDetector gd = playerController.GroundDetector;

        bool unsupported =
            !gd.HasGroundHit ||
            !gd.IsWalkableSlope ||
            gd.DistanceToGround > GroundSnapMaxDistance;

        if (!unsupported)
        {
            lostGroundTime = 0f;
            return false;
        }

        lostGroundTime += Time.deltaTime;

        if (lostGroundTime < LostGroundTime) return false;

        isFinishing = true;

        Vector3 forward = playerController.transform.forward;
        forward.y = 0f;
        forward.Normalize();

        float speed;

        if (anim.IsInSlideLoop())
        {
            speed = loopSpeed;
        }
        else
        {
            Vector3 rv = anim.RootMotionVelocity;
            rv.y = 0f;
            speed = rv.magnitude;
        }

        playerController.MovementController.SetHorizontalVelocity(forward * speed);

        playerStateMachine.ChangeState(
            new PlayerFallState(
                playerController,
                playerStateMachine,
                false));

        return true;
    }

    // ---------- 방향 ----------

    /// <summary>
    /// Slide는 캐릭터가 바라보는 방향(forward)으로 나간다.
    /// 시작하는 순간 캐릭터를 이동 입력 방향(카메라 기준)으로 맞춘다.
    /// </summary>
    private void AlignToInput()
    {
        Transform t = playerController.transform;

        Vector3 dir = playerController.MovementController.GetMoveDirection(
            playerController.InputHandler.Movement,
            playerController.CameraTransform);

        if (dir.sqrMagnitude < 0.01f) return;

        t.rotation = Quaternion.LookRotation(dir);
    }

    // ---------- 캡슐 ----------

    private void LowerCapsule()
    {
        cc = playerController.CharacterController;

        if (cc == null || capsuleLowered) return;

        originalHeight = cc.height;
        originalCenter = cc.center;

        // 캡슐 높이는 반지름 * 2 보다 작아질 수 없다
        float height = Mathf.Max(SlideCapsuleHeight, cc.radius * 2f + 0.01f);

        // 캡슐 아래쪽 끝 높이는 유지하고 위쪽만 낮춘다
        float bottom = originalCenter.y - originalHeight * 0.5f;

        cc.height = height;
        cc.center = new Vector3(originalCenter.x, bottom + height * 0.5f, originalCenter.z);

        capsuleLowered = true;
    }

    private void RestoreCapsule()
    {
        if (cc == null || !capsuleLowered) return;

        cc.height = originalHeight;
        cc.center = originalCenter;

        capsuleLowered = false;
    }

    /// <summary>
    /// 캡슐을 원래 높이로 되돌린다. 지금 위치에서 일어설 수 없으면 false.
    /// 오래 막혀 있으면 앞으로 조금씩 밀어서 천장 밖으로 빼낸다.
    /// </summary>
    private bool TryRestoreCapsule()
    {
        if (!capsuleLowered) return true;

        if (CanStandAt(Vector3.zero))
        {
            RestoreCapsule();
            return true;
        }

        stuckTime += Time.deltaTime;

        if (stuckTime >= StuckPushDelay)
        {
            Vector3 forward = playerController.transform.forward;
            forward.y = 0f;
            forward.Normalize();

            cc.Move(forward * (StuckPushSpeed * Time.deltaTime));
        }

        return false;
    }

    // 지금 위치와, End가 끝났을 때의 위치에서 모두 일어설 수 있는지
    private bool CanStandHereAndAfterEnd()
    {
        if (!capsuleLowered) return true;

        Vector3 forward = playerController.transform.forward;
        forward.y = 0f;
        forward.Normalize();

        return CanStandAt(Vector3.zero) &&
               CanStandAt(forward * EndTravelDistance);
    }

    /// <summary>
    /// offset만큼 떨어진 위치에서 원래 높이의 캡슐로 서도 주변과 겹치지 않는지 검사한다.
    /// 지면과 닿지 않도록 아래쪽 StandCheckLift는 검사하지 않는다. (트리거와 자기 자신은 무시)
    /// </summary>
    private bool CanStandAt(Vector3 offset)
    {
        if (cc == null) return true;

        float r = cc.radius * 0.95f;

        float standBottom = originalCenter.y - originalHeight * 0.5f;
        float standTop = originalCenter.y + originalHeight * 0.5f;

        Vector3 feet = cc.transform.position + offset;

        Vector3 p1 = feet + Vector3.up * (standBottom + StandCheckLift + r);
        Vector3 p2 = feet + Vector3.up * (standTop - 0.02f - r);

        int count = Physics.OverlapCapsuleNonAlloc(
            p1, p2, r, overlapBuffer, ~0, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider col = overlapBuffer[i];

            if (col == null) continue;
            if (col.transform.IsChildOf(cc.transform)) continue;

            return false;
        }

        return true;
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
            loopBlocked = false;
            stallTime = 0f;
        }

        wasInLoop = inLoop;

        if (!inLoop || loopBlocked) return;

        float dt = Time.deltaTime;

        Vector3 forward = playerController.transform.forward;
        forward.y = 0f;
        forward.Normalize();

        // 경사 가속: 내리막(+)이면 빨라지고 오르막(-)이면 느려진다. 평지는 0.
        float slope = DownhillFactor(forward);

        // 마찰: 내리막에서는 약하게, 평지에서는 강하게(속도가 빠를수록 더 강하게)
        float friction = slope > DownhillForceSlope
            ? DownhillDeceleration
            : FlatDeceleration + ExcessSpeedDrag * Mathf.Max(0f, loopSpeed - LoopStartSpeed);

        float accel = -friction + SlopeAccelFactor * Gravity * slope;

        loopSpeed = Mathf.Clamp(loopSpeed + accel * dt, LoopMinSpeed, MaxLoopSpeed);

        Vector3 move = forward * (loopSpeed * dt);

        Transform tr = playerController.transform;
        Vector3 before = tr.position;

        playerController.CharacterController.Move(move);

        Vector3 delta = tr.position - before;
        float moved = Vector3.Dot(delta, forward);        // 실제로 앞으로 간 거리
        float intended = move.magnitude;

        // 스치기만 한 것은 막힘이 아니다.
        // 의도한 이동량의 30% 미만만 가는 상태가 0.15초 이상 이어질 때만 막힘으로 본다.
        if (intended > 0f && moved < intended * 0.3f)
            stallTime += dt;
        else
            stallTime = 0f;

        if (stallTime >= 0.15f)
        {
            loopBlocked = true;
            loopSpeed = 0f;
        }
    }

    /// <summary>
    /// 종료 판정.
    ///  - 이동 입력이 없고 End가 NoInputExitNormalizedTime 이상 재생됨 : 전환 (Idle)
    ///  - 종료 이벤트 전 : 유지
    ///  - 종료 이벤트 ~ 클립 끝 : 이동 입력이 있을 때만 전환 (Move)
    ///  - 클립 끝 : 입력과 상관없이 전환
    /// </summary>
    private bool ShouldFinish(out bool hasMoveInput)
    {
        PlayerAnimationController anim = playerController.PlayerAnimationController;

        bool windowOpened = anim.ParkourExitWindowOpened;
        bool clipComplete = anim.IsMotionComplete(EndStateName);

        hasMoveInput = playerController.InputHandler.Movement.sqrMagnitude > 0.01f;

        // 입력이 없으면 End 도중에 Idle로 넘어간다
        if (!hasMoveInput && anim.SlideEndNormalizedTime() >= NoInputExitNormalizedTime)
            return true;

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
            Vector3 forward = playerController.transform.forward;
            forward.y = 0f;
            forward.Normalize();

            // 달리기 속도로 넘겨서 Animator Speed 파라미터가 1.0(순수 run_fwd)이 되게 한다.
            playerController.MovementController
                .SetHorizontalVelocity(forward * playerController.MovementController.MoveSpeed);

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

        // 어떤 경로로 빠져나가든 캡슐은 반드시 원래대로
        RestoreCapsule();

        anim.SetPlaybackSpeed(1f);
        anim.ClearSlideTilt();
        anim.SetSlideHold(false);
        anim.ResetParkourExitWindow();
        anim.SkipNextRootMotion = false;
    }
}