using UnityEngine;

/// <summary>
/// 파쿠르 동작(Vault, Mantle, Slide, WallRun)의 공통 부모.
/// PlayerController는 구체 동작이 아니라 이 타입만 보고 파쿠르 중인지 판단한다.
/// </summary>
public abstract class PlayerParkourState : PlayerBaseState
{
    protected PlayerParkourState(PlayerController _playerController, PlayerStateMachine _playerStateMachine)
        : base(_playerController, _playerStateMachine)
    {
    }

    // 시작 위치/방향을 맞추는 정렬 구간인지 (정렬 가드를 넣을 때 쓸 자리)
    public virtual bool IsAligning => false;

    // 애니메이터 루트모션을 위치에 반영하는 상태인지.
    // Vault / Mantle / Slide는 기본값(true)을 쓴다. false이면 클립의 이동량을 버리고 상태가 코드로 이동시킨다.
    public virtual bool AcceptsRootMotion => true;

    // 루트모션 이동량을 위치에 반영하기 전에 가공한다. 기본은 그대로 사용.
    // 예) Wall Run은 달리는 방향 성분만 쓰고 옆 이동과 높이 변화는 버린다.
    public virtual Vector3 FilterRootMotion(Vector3 deltaPosition) => deltaPosition;
}