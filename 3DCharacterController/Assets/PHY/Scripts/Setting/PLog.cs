using System.Diagnostics;

/// <summary>
/// 진단 로그 전용 래퍼.
/// 스크립팅 정의 심볼 PARKOUR_LOG가 없으면 PLog.Log 호출이 컴파일 단계에서 통째로 사라진다.
/// 인자로 넘긴 문자열 보간($"...")과 그 안의 함수 호출도 실행되지 않으므로 GC 할당이 생기지 않는다.
/// (런타임 if 문으로 막는 방식은 호출 전에 문자열이 먼저 만들어져서 할당을 막지 못한다)
///
/// 로그가 필요할 때만 Project Settings > Player > Other Settings > Scripting Define Symbols에
/// PARKOUR_LOG를 추가한다. 프로파일링과 배포 빌드에서는 추가하지 않는다.
/// </summary>
public static class PLog
{
    [Conditional("PARKOUR_LOG")]
    public static void Log(object message)
    {
        UnityEngine.Debug.Log(message);
    }
}