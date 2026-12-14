using UnityEngine;

/// <summary>
/// 벽 달리기(Wall Run) 시작 판정 컴포넌트.
/// 공중(Jump / Fall 상태)에서 좌우 레이로 벽을 찾고, 시작 조건을 만족하면 PlayerWallRunState로 전환한다.
///
/// 시작 조건 (모두 만족해야 한다)
///  1) 공중이다 (지면 위에서 벽 옆을 달릴 때는 붙지 않는다)
///  2) 벽 레이어의 거의 수직인 면이 좌우 레이에 감지된다
///  3) 이동 입력이 벽 쪽을 향한다
///  4) 벽면을 따라가는 방향의 수평 속도 성분이 minTangentSpeed 이상이다
///  5) 재부착 대기 시간이 지났다
///
/// 시작에 별도 키 입력은 없다. 점프로 벽에 닿으면 붙는다.
/// </summary>
public class WallRunDetector : MonoBehaviour
{
    /// <summary>
    /// 시작 판정이 통과했을 때 PlayerWallRunState에 넘기는 정보
    /// </summary>
    public struct WallRunHit
    {
        public Vector3 Point;          // 레이 충돌 지점
        public Vector3 Normal;         // 벽에서 플레이어 쪽을 향하는 수평 법선
        public Vector3 RunDirection;   // 벽을 따라 달리는 수평 방향
        public bool IsRight;           // 벽이 달리는 방향 기준 오른쪽인가
        public float TangentSpeed;     // 벽면 방향 속도 (m/s)
        public float Distance;         // 레이 시작점에서 벽까지 거리
    }

    // 정면 기준 좌우 레이 각도 (90 = 완전한 옆, 60 = 비스듬히 앞)
    private static readonly float[] RayAngles = { 90f, 60f };

    [Header("Wall Detection")]
    [Tooltip("달릴 수 있는 벽이 속한 레이어. 비어 있으면 아무것도 감지하지 않는다.")]
    [SerializeField] private LayerMask wallLayer;
    [Tooltip("레이 시작 높이(발 기준, m). 가슴 높이 정도로 둔다.")]
    [SerializeField, Min(0.1f)] private float rayHeight = 1.0f;
    [Tooltip("레이 길이(m). 캐릭터 중심에서 잰다. 캡슐 반지름(0.2)을 포함한다.")]
    [SerializeField, Min(0.1f)] private float rayLength = 0.8f;
    [Tooltip("벽 법선의 y 성분이 이 값 이하인 면만 벽으로 본다. 0 = 완전한 수직.")]
    [SerializeField, Range(0f, 1f)] private float maxWallNormalY = 0.3f;

    [Header("Start Conditions")]
    [Tooltip("벽면을 따라가는 수평 속도가 이 값 이상이어야 시작한다 (m/s)")]
    [SerializeField, Min(0f)] private float minTangentSpeed = 4f;
    [Tooltip("입력 방향과 벽 방향(벽 안쪽)의 내적이 이 값 이상이어야 시작한다")]
    [SerializeField, Range(0f, 1f)] private float inputTowardWallMin = 0.2f;
    [Tooltip("Wall Run이 끝난 뒤 다시 붙지 못하는 시간(초)")]
    [SerializeField, Min(0f)] private float reattachCooldown = 0.4f;

    [Header("Debug")]
    [SerializeField] private bool showDebugLog = true;
    [SerializeField] private bool drawDebugRays = true;

    private const string LogTag = "[WallRun diag v3]";

    // 시작 거부 로그 출력 간격 (벽에 닿았는데 조건이 안 맞을 때만 출력한다)
    private const float RejectLogInterval = 0.25f;

    private float blockedUntil;
    private float nextRejectLogTime;
    private bool warnedNoLayer;

    public LayerMask WallLayer => wallLayer;
    public float RayHeight => rayHeight;
    public float RayLength => rayLength;
    public float MaxWallNormalY => maxWallNormalY;

    /// <summary>
    /// Wall Run 종료 직후 재부착을 막는 대기 시간을 시작한다.
    /// </summary>
    public void StartCooldown()
    {
        blockedUntil = Time.time + reattachCooldown;
    }

    /// <summary>
    /// 시작 조건을 판정하고, 통과하면 PlayerWallRunState로 전환한다.
    /// Jump / Fall 상태가 공중 구간에서 매 프레임 호출한다.
    /// </summary>
    /// <param name="fromState">로그용 호출 상태 이름 (예: "Jump", "Fall")</param>
    public bool TryStartWallRun(
        PlayerController playerController,
        PlayerStateMachine playerStateMachine,
        string fromState)
    {
        if (!TryDetect(playerController, out WallRunHit hit))
            return false;

        Log(
            $"시작 판정 통과 ({fromState}): " +
            $"벽 {(hit.IsRight ? "오른쪽" : "왼쪽")}, " +
            $"속도 {hit.TangentSpeed:F2}m/s, " +
            $"거리 {hit.Distance:F2}m");

        PlayerWallRunState wallRun = playerStateMachine.WallRunState;
        wallRun.SetStartHit(hit);
        playerStateMachine.ChangeState(wallRun);

        return true;
    }

    /// <summary>
    /// 시작 조건 판정만 수행한다 (상태 전환 없음).
    /// </summary>
    public bool TryDetect(PlayerController playerController, out WallRunHit hit)
    {
        hit = default;

        if (playerController == null || Time.time < blockedUntil)
            return false;

        if (wallLayer.value == 0)
        {
            if (!warnedNoLayer)
            {
                warnedNoLayer = true;
                Debug.LogWarning($"{LogTag} WallRunDetector의 Wall Layer가 비어 있어 벽을 감지하지 않습니다.");
            }

            return false;
        }

        // 1) 공중에서만 시작한다
        if (playerController.GroundDetector.IsGrounded)
            return false;

        Vector3 velocity = playerController.MovementController.CurrentHorizontalVelocity;
        velocity.y = 0f;

        if (velocity.sqrMagnitude < 0.01f)
            return false;

        Vector3 forward = velocity.normalized;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 origin = transform.position + Vector3.up * rayHeight;

        // 2) 좌우 레이로 가장 가까운 벽 찾기
        if (!FindClosestWall(origin, forward, right, out RaycastHit wallHit))
            return false;

        // 이 아래부터는 벽에 닿았는데 조건이 맞지 않을 때만 거부 로그가 나온다
        if (Mathf.Abs(wallHit.normal.y) > maxWallNormalY)
        {
            LogReject($"경사진 벽 (normal.y {wallHit.normal.y:F2})");
            return false;
        }

        Vector3 normal = wallHit.normal;
        normal.y = 0f;

        if (normal.sqrMagnitude < 0.01f)
        {
            LogReject("수평 법선 없음");
            return false;
        }

        normal.Normalize();

        // 3) 입력이 벽 쪽을 향하는가
        Vector3 inputDir = playerController.MovementController.GetMoveDirection(
            playerController.InputHandler.Movement,
            playerController.CameraTransform);

        if (inputDir.sqrMagnitude < 0.01f)
        {
            LogReject("이동 입력 없음");
            return false;
        }

        float toward = Vector3.Dot(inputDir, -normal);

        if (toward < inputTowardWallMin)
        {
            LogReject($"입력이 벽 쪽이 아님 (내적 {toward:F2} < {inputTowardWallMin:F2})");
            return false;
        }

        // 4) 벽면 방향 속도
        Vector3 tangent = Vector3.ProjectOnPlane(velocity, normal);
        tangent.y = 0f;

        float tangentSpeed = tangent.magnitude;

        if (tangentSpeed < minTangentSpeed)
        {
            LogReject($"벽면 방향 속도 부족 ({tangentSpeed:F2} < {minTangentSpeed:F2})");
            return false;
        }

        Vector3 runDirection = tangent / tangentSpeed;
        Vector3 runRight = Vector3.Cross(Vector3.up, runDirection);

        hit = new WallRunHit
        {
            Point = wallHit.point,
            Normal = normal,
            RunDirection = runDirection,
            IsRight = Vector3.Dot(-normal, runRight) > 0f,
            TangentSpeed = tangentSpeed,
            Distance = wallHit.distance
        };

        return true;
    }

    private bool FindClosestWall(Vector3 origin, Vector3 forward, Vector3 right, out RaycastHit closest)
    {
        closest = default;
        bool found = false;
        float bestDistance = float.MaxValue;

        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < RayAngles.Length; i++)
            {
                float rad = RayAngles[i] * Mathf.Deg2Rad;
                Vector3 dir = forward * Mathf.Cos(rad) + right * (side * Mathf.Sin(rad));

                bool hitWall = Physics.Raycast(
                    origin,
                    dir,
                    out RaycastHit h,
                    rayLength,
                    wallLayer,
                    QueryTriggerInteraction.Ignore);

                if (drawDebugRays)
                {
                    Debug.DrawRay(origin, dir * rayLength, hitWall ? Color.green : Color.red);
                }

                if (hitWall && h.distance < bestDistance)
                {
                    bestDistance = h.distance;
                    closest = h;
                    found = true;
                }
            }
        }

        return found;
    }

    // 거부 사유 로그. PARKOUR_LOG가 없으면 호출과 인자(문자열 생성)가 컴파일에서 사라진다.
    [System.Diagnostics.Conditional("PARKOUR_LOG")]
    private void LogReject(string reason)
    {
        if (showDebugLog && Time.time >= nextRejectLogTime)
        {
            nextRejectLogTime = Time.time + RejectLogInterval;
            Debug.Log($"{LogTag} 시작 거부: {reason}");
        }
    }

    [System.Diagnostics.Conditional("PARKOUR_LOG")]
    private void Log(string message)
    {
        if (showDebugLog)
        {
            Debug.Log($"{LogTag} {message}");
        }
    }
}