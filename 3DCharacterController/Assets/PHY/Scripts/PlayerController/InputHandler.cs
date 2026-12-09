using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 플레이어 입력 값을 관리하는 입력 처리 컴포넌트
/// 이동, 점프, 슬라이드, 카메라 Look 입력을 상태와 컨트롤러에서
/// 사용할 수 있게 제공함
/// </summary>
public class InputHandler : MonoBehaviour
{
    public Vector2 Movement { get; private set; }
    public Vector2 Look { get; private set; }
    [Header("점프 입력 버퍼")]
    [Tooltip("점프 키를 누른 뒤 이 시간(초) 안에 처리되지 않으면 입력을 버린다. 착지 직전에 누른 점프는 살리고, 오래된 입력이 뒤늦게 발동하는 것을 막는다")]
    [SerializeField, Min(0.01f)] private float jumpBufferTime = 0.15f;

    [Tooltip("켜면 점프 키 입력 시각과 처리까지 걸린 시간을 콘솔에 출력한다 (확인용, 평소에는 끔)")]
    [SerializeField] private bool logInput = false;

    private bool jumpRequested;
    private float jumpRequestTime;

    /// <summary>
    /// 점프 입력이 대기 중이고 버퍼 시간이 지나지 않았으면 true.
    /// 어떤 상태도 소비하지 않은 오래된 입력은 시간이 지나면 저절로 false가 된다
    /// </summary>
    public bool JumpPressed
    {
        get
        {
            if (!jumpRequested) return false;

            if (Time.unscaledTime - jumpRequestTime > jumpBufferTime)
            {
                jumpRequested = false;

                if (logInput)
                {
                    Debug.Log($"[Input] 점프 입력 만료 (처리되지 않음, {jumpBufferTime * 1000f:F0}ms 초과)");
                }

                return false;
            }

            return true;
        }
    }
    public bool IsSlidePressed { get; private set; }

    // 슬라이드 키를 누른 순간 1회만 true (소비하면 false)
    public bool SlideStarted { get; private set; }

    /// <summary>
    /// 이동 입력 상태 저장
    /// </summary>
    /// <param name="value">이동 입력값</param>
    public void OnMove(InputValue value)
    {
        Movement = value.Get<Vector2>();

    }

    /// <summary>
    /// 점프 입력 상태 저장 
    /// </summary>
    public void OnJump()
    {
        jumpRequested = true;
        jumpRequestTime = Time.unscaledTime;

        if (logInput)
        {
            Debug.Log($"[Input] 점프 입력 frame={Time.frameCount} t={jumpRequestTime:F3}");
        }
    }

    /// <summary>
    /// 슬라이드 입력 상태 저장 (누름/뗌 모두 호출됨)
    /// </summary>
    public void OnSlide(InputValue value)
    {
        IsSlidePressed = value.isPressed;

        if (IsSlidePressed)
        {
            SlideStarted = true;
        }
    }

    /// <summary>
    /// 마우스 Look 입력값 저장
    /// </summary>
    /// <param name="value">마우스 Look 입력값</param>
    public void OnLook(InputValue value)
    {
        Look = value.Get<Vector2>();
    }

    /// <summary>
    /// 점프 입력 초기화 
    /// </summary>
    public void ResetJumpInput()
    {
        if (logInput && jumpRequested)
        {
            Debug.Log($"[Input] 점프 입력 처리 frame={Time.frameCount} 지연={(Time.unscaledTime - jumpRequestTime) * 1000f:F0}ms");
        }

        jumpRequested = false;
    }

    public void ResetSlideInput()
    {
        SlideStarted = false;
    }
}