using UnityEngine;

/// <summary>
/// 카메라 한 구도를 담는 에셋. Project 창에서 우클릭 → Create → Parkour Camera → Camera Profile
/// </summary>
[CreateAssetMenu(fileName = "CameraProfile", menuName = "Parkour Camera/Camera Profile")]
public class CameraProfile : ScriptableObject
{
    [Tooltip("수직 FOV(도). 16:9에서 가로 90도는 수직 약 59도")]
    public float verticalFov = 59f;

    [Tooltip("추적점에서 카메라까지의 거리(m)")]
    [Min(0.5f)] public float distance = 6f;

    [Tooltip("플레이어 발 위치 기준 추적점 높이(m)")]
    public float pivotHeight = 1.4f;

    [Tooltip("카메라를 오른쪽으로 옮기는 거리(m). 0이면 끔. 벽 달리기 프로파일은 크기만 넣는다(방향은 벽 반대쪽으로 자동)")]
    public float shoulderOffset = 0.4f;

    [Tooltip("카메라 롤(도). 벽 달리기 프로파일은 크기만 넣는다(방향은 벽 쪽에 따라 자동)")]
    public float roll = 0f;

    [Tooltip("카메라 시선만 위로 드는 각도(도). 양수면 위를 본다. 카메라 위치와 이동 입력 방향은 바뀌지 않고 마우스 피치에 더해지는 연출값이다")]
    [Range(-30f, 45f)] public float pitchOffset = 0f;

    [Header("롤 펄스 (진입 직후만 기울고 곧 풀림, 0이면 끔)")]
    [Tooltip("진입 후 롤을 최대값으로 유지하는 시간(초). 0이면 펄스를 쓰지 않고 롤을 계속 유지한다. 벽 달리기 프로파일에는 적용되지 않는다")]
    [Min(0f)] public float rollPeakTime = 0f;

    [Tooltip("유지 시간이 지난 뒤 롤이 줄어드는 비율. 0.4면 최대 롤의 40%로 풀린다")]
    [Range(0f, 1f)] public float rollSettleRatio = 0.4f;

    [Tooltip("최대 롤에서 풀린 롤로 줄어드는 데 걸리는 시간(초)")]
    [Min(0.01f)] public float rollSettleTime = 0.3f;

    [Header("전환 시간")]
    [Tooltip("이 프로파일로 들어갈 때 걸리는 시간(초)")]
    [Min(0.01f)] public float transitionIn = 0.25f;

    [Tooltip("이 프로파일에서 지상 구도로 돌아올 때 걸리는 시간(초)")]
    [Min(0.01f)] public float transitionOut = 0.3f;
}