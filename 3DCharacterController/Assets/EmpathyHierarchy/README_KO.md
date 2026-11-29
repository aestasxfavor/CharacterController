# Empathy Hierarchy

[English](README.md)

Hierarchy를 한눈에 읽히게 만들어 주는 에디터 확장입니다. 룰에 따라 줄에 색을 칠하고, 북마크, 씬 선택기, 사진을 넣을 수 있는 메모 데스크를 제공합니다.
에디터 전용이라 씬이나 빌드에는 아무것도 추가되지 않습니다.

- **Unity:** 6.3 – 6.7. 클래식 Hierarchy는 지원하는 모든 버전에서 동작하고, 새 UI Toolkit Hierarchy는 6.5부터 지원합니다.
- **테마:** 다크 에디터 테마를 권장합니다. 이 도구의 창은 항상 어두운 모습을 유지하고, Unity의 창 테두리만 에디터 테마를 따릅니다.

---

## 시작하기

1. 패키지를 가져옵니다. 모든 파일은 `Assets/EmpathyHierarchy` 안에 있습니다.
2. 씬을 엽니다. 기본 **Naming Rules**(Manager, Camera, Light, Level, UI…)에 맞는 줄은 바로 색이 칠해집니다.
3. **Tools > Empathy Hierarchy > Rules**에서 룰 세트, 테마, 채우기 방식을 고릅니다.
4. 오브젝트를 선택하고 **Alt + E**(또는 줄에서 **Alt + 우클릭**)를 누르면 그 오브젝트에만 모양을 줄 수 있습니다.

설정: **Edit > Project Settings > Empathy Hierarchy**

---

## 기능

### 룰 (Rules)
오브젝트가 자동으로 모양을 얻습니다. 오브젝트에 직접 준 모양이 항상 룰보다 우선합니다.

- **Naming Rules Base:** 오브젝트 이름에 들어 있는 단어로 찾습니다(`Manager`, `Light`, `Level`…).
- **Component Rules Base:** 붙어 있는 컴포넌트로 찾습니다(`Camera`, `Light`, `Canvas`, `AudioSource`…). `Name*`은 이름이 `Name`으로 시작하는 모든 컴포넌트에 맞습니다.
- **Custom Rules:** 직접 만든 룰만 씁니다.

한 번에 하나의 세트만 사용됩니다. 각 룰은 이름 **또는** 컴포넌트로 찾을 수 있고, 색, 그라데이션, 아이콘, 굵게를 따로 가집니다.

룰(또는 ⋮⋮ 손잡이)을 끌어서 순서를 바꿀 수 있습니다. 위에 있는 룰이 우선합니다. 룰을 우클릭하면 맨 위나 맨 아래로 옮길 수 있습니다.

**Inside a matched parent**는 룰에 맞은 오브젝트 아래에서 또 맞는 오브젝트를 어떻게 보여줄지 정합니다.
- **Top match only:** 가장 위의 것만 칠합니다.
- **Match all:** 모두 칠합니다.
- **Match all · icon only:** 아래쪽은 아이콘만 바꿉니다.
- **Match all · own tint:** 아래쪽은 자기 색을 옅게 칠합니다.

Edit Style 창의 **Make Rule**은 오브젝트의 모양을 룰로 만듭니다. 옆에 뜨는 작은 창에서 세 가지를 고릅니다.
- 룰 이름
- 찾을 이름과 컴포넌트(오브젝트에 직접 만든 스크립트가 있으면 그것이 먼저 선택됩니다)
- 룰을 넣을 세트

### Edit Style (Alt + E)
오브젝트마다 다음을 줄 수 있습니다.
- 색, 그라데이션
- 채우기(Soft / Solid / Outline)
- 굵게
- 아이콘(Default / Auto / 내장 아이콘이나 프로젝트 아이콘)
- "자식도 같이 칠하기"

여러 오브젝트를 한꺼번에 선택해도 됩니다.

### 구분선 (Separators)
오브젝트 이름을 `---`, `===`, `//`로 시작하면(접두사는 설정에서 바꿀 수 있습니다) 구분선 막대가 됩니다. **GameObject > Empathy Hierarchy > Create Separator**로 만들면 EditorOnly 태그가 붙어 빌드에서 빠집니다.

### 북마크 (Bookmarks)
- 줄을 **Alt + 클릭**하면 북마크를 추가하거나 뺍니다. 북마크된 줄은 이름 뒤에 ★이 붙습니다.
- **Alt + 1…9**로 1…9번 북마크로 바로 이동합니다.
- **Bar:** 새 Hierarchy 안에 표시됩니다.
- **Tab:** 클래식 Hierarchy와 함께 쓰는 별도의 Bookmarks 창입니다.
- 북마크를 클릭하면 그 오브젝트로 이동합니다. 부모가 펼쳐지고 선택됩니다.
- 끌어서 순서를 바꾸거나, 메모로 끌어다 놓을 수 있습니다.
- 칩 크기는 설정에서 조절할 수 있습니다.

### 씬 선택기 (Alt + Shift + S)
씬 줄의 ▾ 버튼에서 씬을 열거나, 추가하거나, 전환합니다.

### 메모 데스크 (Memo Desk)
오브젝트에 붙이는 메모입니다. 페이지와 두 단 나누기를 지원합니다.

- `/`를 입력하면 서식 메뉴가 나옵니다.
  - 제목, 부제목
  - 인용, 강조 상자
  - 코드
  - 체크리스트
  - 사진 붙여넣기, 사진 파일
  - 구분선
- `- ` 또는 `1. `을 입력하면 목록이 시작됩니다.
- **사진**
  - Ctrl/Cmd + V, 이미지 파일 끌어다 놓기, `/` 메뉴로 넣을 수 있습니다.
  - 사진을 클릭하면 정렬, 복사(Ctrl/Cmd + C), 삭제를 할 수 있습니다. 삭제는 먼저 물어봅니다.
- **실행 취소:** 메모 안에서 Ctrl/Cmd + Z로 되돌리고, Ctrl + Y 또는 Ctrl/Cmd + Shift + Z로 다시 실행합니다.
- 메모 바를 끌어서 순서를 바꿀 수 있습니다.

### 줄 표시 (Row widgets)
- 자식 개수
- 태그 / 레이어
- 활성 체크박스
- 트리 라인
- 줄무늬 배경

각각 설정에서 켜고 끌 수 있습니다.

### 프리셋 (Presets)
다른 프로젝트로 모양을 가져가거나 공유할 수 있습니다. Rules 창 맨 위의 **Export** / **Import**를 누르거나 **Tools > Empathy Hierarchy > Preset**을 씁니다.
`.ehpreset` 파일 하나에 다음이 들어갑니다.

- **Rules**
  - Naming, Component, Custom 룰 세트
  - 사용 중인 세트, 채우기, Inside a matched parent
  - 테마
  - 톤
- **Settings:** **Project Settings > Empathy Hierarchy**의 모든 항목. 예를 들면 다음과 같습니다.
  - 태그 & 레이어
  - 자식 개수 배지
  - 트리 라인
  - 활성 체크박스
  - 북마크 바 모드
  - 구분선
  - 강조 표시
  - 아이콘 목록

메모, 북마크, 오브젝트별 모양은 그 프로젝트의 오브젝트에 묶여 있어서 프리셋에 들어가지 않습니다.
가져오기는 현재 값을 바꿔치기합니다. 그 전에 현재 값을 `Library/EmpathyHierarchy/Backups`에 백업합니다.
같은 프로젝트 안에서는 내보낼 필요가 없습니다. 모든 값이 `ProjectSettings/EmpathyHierarchy/`에 있어서 버전 관리로 팀과 공유됩니다.

---

## 단축키

모두 **Edit > Shortcuts > Empathy Hierarchy**에서 바꿀 수 있습니다.

| 동작 | 기본 키 |
|---|---|
| Edit Style | Alt + E (또는 줄에서 Alt + 우클릭) |
| 굵게 켜기/끄기 | Alt + B |
| 모두 접기 | Alt + Shift + C |
| 북마크 1…9 | Alt + 1…9 |
| 북마크 추가 / 빼기 | 줄을 Alt + 클릭 |
| 씬 선택기 | Alt + Shift + S |

---

## 저장 위치

모든 값은 `ProjectSettings/EmpathyHierarchy/`에 저장됩니다. 버전 관리에 올려 팀과 공유할 수 있습니다.

| 파일 | 내용 |
|---|---|
| `Settings.asset` | 설정 |
| `Rules.asset` | 룰 세트 |
| `Scenes/<scene>.json` | 오브젝트별 모양 (씬마다 한 파일) |
| `Bookmarks.json` | 북마크 |
| `Memos.asset` | 메모 |
| `MemoImages/` | 메모 사진 (PNG, 긴 변 최대 1600px) |

씬, 프리팹, 빌드는 절대 수정하지 않습니다.

---

## 도움말

- **Tools > Empathy Hierarchy > Help > Create Diagnostics Report**를 누르면 `Logs/EmpathyHierarchy/hierarchy_diag.txt`가 만들어집니다. 문제를 알려주실 때 이 파일을 함께 보내주세요.
- **Tools > Empathy Hierarchy > Use New Hierarchy…**에서 새 Hierarchy로 바꾸는 방법을 볼 수 있습니다(Unity 6.5 이상).

## 자주 묻는 질문

**"Problem detected while opening the Scene file"이나 "Missing Prefab" 경고에 EHScenePopup.cs가 나와요.**
씬 안에 프로젝트에서 사라진 프리팹이 남아 있어서 생기는 경고입니다. Unity는 그 씬을 열 때마다 이 경고를 띄웁니다.
씬 선택기로 씬을 열었기 때문에 EHScenePopup.cs가 찍힐 뿐이고, Project 창에서 열어도 같은 경고가 나옵니다.
씬을 열고 Hierarchy에서 빨간 "Missing Prefab" 오브젝트를 찾아 지우거나, 빠진 에셋을 다시 가져온 뒤 씬을 저장하면 해결됩니다.

**일부 줄의 태그 / 레이어 옆에 작은 아이콘이 따로 보여요 (예: Main Camera의 Cinemachine 아이콘).**
다른 패키지가 그리는 아이콘입니다. 예를 들어 Cinemachine은 Cinemachine Brain이 붙은 오브젝트에 표시를 그립니다.
그 패키지의 설정에서 끌 수 있습니다: **Edit > Preferences > Cinemachine**

**라이트 에디터 테마에서 색이 어색해 보여요.**
다크 테마를 권장합니다. 이 도구의 창은 어두운 모습을 유지하고, Unity의 창 테두리만 에디터 테마를 따릅니다.

## 삭제

`Assets/EmpathyHierarchy` 폴더를 지웁니다. 저장된 데이터까지 지우려면 `ProjectSettings/EmpathyHierarchy`도 지웁니다.
