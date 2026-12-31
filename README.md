# 3D Character Controller

Unity와 C#으로 제작한 3D 캐릭터 컨트롤러 개인 기술 데모입니다.
1차로 이동·점프·낙하·착지를 상태 기반으로 구현했고, 2차에서 **기존 컨트롤러 위에 파쿠르 동작(Rolling, Vault, Mantle, Slide, Wall Run)을 확장**했습니다.

## 시연 영상

| 2차 완성 버전 (2026.12) | 1차 완성 버전 (2026.05) |
|---|---|
| [YouTube](https://youtu.be/0G3Pakk6A3I) | [YouTube](https://youtu.be/CF7NiWzTbsY) |

## 프로젝트 정보

* 1차 개발: 2026.04.01 ~ 2026.05.15 (기본 컨트롤러)
* 2차 확장: 2026.10.24 ~ 2026.12.31 (파쿠르 확장)
* 개발 환경: Unity 6000.0.66f2 → 6000.3.15f1 / C# / GitHub
* AI 도구: ChatGPT, Claude (설계 검토, 구현, 디버깅 보조)

## 파쿠르 동작

| 동작 | 실행 조건 | 설명 |
|---|---|---|
| Vault | 장애물 앞에서 `Space` | 낮은 장애물을 짚고 넘기 |
| Mantle | 장애물 앞에서 `Space` | 높은 장애물을 잡고 올라서기 |
| Slide | 속도 4m/s 이상에서 `Left Shift` (25° 이상 내리막은 자동) | 낮은 틈 통과, 내리막 가속, 오르막에서 해제 |
| Wall Run | 공중에서 속도 4m/s 이상으로 벽 쪽 입력 | 좌우 벽 달리기 |
| Rolling | 2m 이상 낮은 곳으로 이동 점프, 또는 Wall Run 뒤 0.5m 이상 낙하 | 구르기 착지 |

## 조작

| 입력 | 동작 |
|---|---|
| `W` `A` `S` `D` | 이동 |
| 마우스 | 시점 |
| `Space` | 점프, Vault, Mantle |
| `Left Shift` | Slide |

## 주요 구현

* 카메라 기준 3인칭 이동 및 이동 방향 기반 회전
* 제자리 점프와 이동 점프 분리 (애니메이션, 준비 시간), 0.15초 점프 입력 버퍼
* 낙하 중 방향 입력 제한, 기존 수평 관성 유지
* SphereCast 기반 지면 및 경사 판정
* 상태 기반 행동 관리 및 애니메이션 연동 (파쿠르는 루트 모션과 코드 이동을 함께 사용)
* 장애물 감지·조건 판정 모듈과 벽 감지 모듈
* 동작별 카메라 프로파일, 이동 방향 자동 정렬, 속도 연동 후처리
* 경사 발 IK

## 컨트롤러 구조

```
PlayerController
├─ InputHandler
├─ MovementController
├─ JumpController
├─ GroundDetector
├─ HighFallDetector
├─ PlayerStateMachine
├─ PlayerAnimationController
├─ CameraController
├─ WallRunDetector            (2차)
└─ ParkourController          (2차, Vault·Mantle)
   ├─ ParkourDetector
   └─ ParkourConditionChecker

카메라 연출: ParkourCameraDirector, CameraProfile, SpeedPostProcessController
```

`PlayerController`는 모듈을 연결하고 실행 흐름을 조정합니다.

```
PlayerBaseState
├─ PlayerIdleState
├─ PlayerMoveState
├─ PlayerJumpState
├─ PlayerFallState
├─ PlayerRollingState        (2차)
└─ PlayerParkourState        (2차, 파쿠르 공통 기반)
   ├─ PlayerVaultState
   ├─ PlayerMantleState
   ├─ PlayerSlideState
   └─ PlayerWallRunState
```

`PlayerStateMachine`은 상태 교체만 담당하고, 전환 조건은 각 상태가 판단합니다. 상태 객체는 한 번 만들어 재사용합니다.

## 주요 문제 해결

| 문제 | 해결 |
|---|---|
| 제자리 점프 후 이동이 잠김 | 로그로 접지 판정 시점의 어긋남을 찾아, `Move()` 직후의 접지 결과를 다음 프레임에 사용 |
| Mantle이 가끔 벽 앞 공중에서 끝남 | 상태 전환 첫 프레임의 루트 모션 1회를 무시 (`SkipNextRootMotion`) |
| 프레임마다 GC 할당 발생 | 진단 로그를 조건부 컴파일(`PLog`)로 변경 |

## 성능

| 지표 (AnimatorTest 씬) | 수정 전 (12-12) | 수정 후 (12-13) |
|---|---|---|
| 프레임당 평균 GC 할당 | 7.98 B | 0.231 B (−97.1%) |

* 최종 맵 플레이(12-29): 프레임당 GC 0.38 B, Main Thread 평균 2.03ms, GPU 평균 1.78ms
* 측정 환경: Development Build, Mono, 1920×1080, VSync 끔, i5-11400 / RTX 3050
* 수정 후 값에는 Rendering Debugger UI를 끈 측정 환경 보정이 포함되어 있습니다.

## 리소스

IdaFaber 캐릭터 모델, Mixamo 등 애니메이션 에셋, 지인에게 제공받은 클립을 사용했습니다.
캐릭터 제어 로직(이동, 점프, 지면 판정, 상태 전환, 파쿠르 판정)은 직접 구현했습니다.

## 상세 문서

설계 과정, 동작별 조건, 문제 해결과 측정 과정은 [노션 상세 문서](https://river-goal-1ae.notion.site/3D-Character-Controller-3bf1270d8f2680f88036dcbada50ed4f)에 정리했습니다.
