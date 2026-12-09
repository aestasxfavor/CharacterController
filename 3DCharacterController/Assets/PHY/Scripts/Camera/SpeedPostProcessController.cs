using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 속도감 전용 후처리 Volume의 weight를 속도와 상태로 제어 (5단계)
/// Global Volume 오브젝트에 붙이거나, Volume을 인스펙터에 연결
///
/// weight = 속도 비율에 따른 값과 상태별 값 중 큰 쪽
///  - 속도 비율 0 → idleWeight, 1(질주) → sprintWeight, 1.5(가속) → boostWeight
///  - 슬라이드, 벽 달리기 중에는 해당 상태의 weight 이상으로 올림
/// 올라갈 때와 내려올 때 시간을 따로 줘서 갑자기 켜지거나 꺼지지 않게 함
/// </summary>
public class SpeedPostProcessController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Volume speedVolume;
    [SerializeField] private ParkourCameraDirector cameraDirector;
    [SerializeField] private PlayerController playerController;

    [Header("Speed Weight (속도 비율 기준)")]
    [Tooltip("멈춰 있을 때 weight")]
    [SerializeField, Range(0f, 1f)] private float idleWeight = 0.2f;

    [Tooltip("기본 질주(속도 비율 1) 때 weight")]
    [SerializeField, Range(0f, 1f)] private float sprintWeight = 0.5f;

    [Tooltip("속도 비율이 Boost Ratio 이상일 때 weight")]
    [SerializeField, Range(0f, 1f)] private float boostWeight = 1f;

    [Tooltip("boostWeight에 도달하는 속도 비율 (카메라 Director의 속도 비율 상한과 같은 1.5 권장)")]
    [SerializeField, Min(1.01f)] private float boostRatio = 1.5f;

    [Header("State Weight (이 상태일 때 최소 weight)")]
    [SerializeField, Range(0f, 1f)] private float slideWeight = 1f;
    [SerializeField, Range(0f, 1f)] private float wallRunWeight = 0.8f;

    [Header("Smoothing (초)")]
    [SerializeField, Min(0.01f)] private float riseTime = 0.2f;
    [SerializeField, Min(0.01f)] private float fallTime = 0.4f;

    [Header("Debug")]
    [Tooltip("켜면 weight를 1초마다 콘솔에 출력")]
    [SerializeField] private bool logWeight = false;

    private float currentWeight;
    private float weightVelocity;
    private float nextLogTime;

    private void Reset()
    {
        FindReferences();
    }

    private void Awake()
    {
        FindReferences();
    }

    private void FindReferences()
    {
        if (speedVolume == null)
        {
            speedVolume = GetComponent<Volume>();
        }

        if (cameraDirector == null)
        {
            cameraDirector = FindFirstObjectByType<ParkourCameraDirector>();
        }

        if (playerController == null)
        {
            playerController = FindFirstObjectByType<PlayerController>();
        }
    }

    private void OnEnable()
    {
        if (speedVolume != null)
        {
            currentWeight = speedVolume.weight;
        }
    }

    private void Update()
    {
        if (speedVolume == null)
        {
            return;
        }

        if (cameraDirector == null || playerController == null)
        {
            FindReferences();
            return;
        }

        float target = GetTargetWeight();
        float smoothTime = target > currentWeight ? riseTime : fallTime;

        currentWeight = Mathf.SmoothDamp(
            currentWeight,
            target,
            ref weightVelocity,
            smoothTime,
            Mathf.Infinity,
            Time.deltaTime);

        speedVolume.weight = Mathf.Clamp01(currentWeight);

        if (logWeight && Time.time >= nextLogTime)
        {
            nextLogTime = Time.time + 1f;

            Debug.Log(
                $"[SpeedPP] state={playerController.CameraState} spd={cameraDirector.SpeedRatio:F2} " +
                $"target={target:F2} weight={speedVolume.weight:F2}");
        }
    }

    private float GetTargetWeight()
    {
        float ratio = cameraDirector.SpeedRatio;

        float speedWeight = ratio <= 1f
            ? Mathf.Lerp(idleWeight, sprintWeight, Mathf.Clamp01(ratio))
            : Mathf.Lerp(sprintWeight, boostWeight, Mathf.InverseLerp(1f, boostRatio, ratio));

        float stateWeight = 0f;

        switch (playerController.CameraState)
        {
            case PlayerCameraState.Slide:
                stateWeight = slideWeight;
                break;
            case PlayerCameraState.WallRun:
                stateWeight = wallRunWeight;
                break;
        }

        return Mathf.Max(speedWeight, stateWeight);
    }
}