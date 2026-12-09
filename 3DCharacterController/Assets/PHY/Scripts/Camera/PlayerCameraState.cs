/// <summary>
/// 카메라 연출용 플레이어 상태 구분
/// 2단계에서는 Ground, Air만 전용 프로파일을 쓰고 나머지는 Ground 프로파일로 대체됨
/// </summary>
public enum PlayerCameraState
{
    Ground,
    Air,
    WallRun,
    Slide,
    Vault,
    Mantle,
    Rolling
}